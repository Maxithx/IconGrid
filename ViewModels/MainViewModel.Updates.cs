using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using IconGrid.Helpers;
using IconGrid.Helpers.Common;
using IconGrid.Helpers.Updates;

namespace IconGrid.ViewModels
{
    /// <summary>
    /// In-app updates: a daily (silent) check against GitHub Releases, the About-page UI state and
    /// the download/apply flow. The portable ZIP is applied by <c>Tools\IconGridUpdate.ps1</c>
    /// (elevated) because a running app cannot replace its own files.
    /// </summary>
    public partial class MainViewModel
    {
        private enum UpdateState
        {
            Idle,
            Checking,
            UpToDate,
            Available,
            Downloading,
            Ready,
            Failed,
            Blocked
        }

        private readonly UpdateService _updateService = new();
        private UpdateInfo? _pendingUpdate;
        private UpdateState _updateState = UpdateState.Idle;
        private string _updateStateArgument = string.Empty;
        private bool _isUpdateBusy;
        private double _updateProgressPercent;

        private RelayCommand? _checkForUpdatesCommand;
        private RelayCommand? _applyUpdateCommand;
        private RelayCommand? _skipUpdateCommand;
        private RelayCommand? _openUpdatePageCommand;

        public RelayCommand CheckForUpdatesCommand =>
            _checkForUpdatesCommand ??= new RelayCommand(_ => CheckForUpdates(force: true));

        public RelayCommand ApplyUpdateCommand =>
            _applyUpdateCommand ??= new RelayCommand(_ => _ = ApplyUpdateAsync());

        public RelayCommand SkipUpdateCommand =>
            _skipUpdateCommand ??= new RelayCommand(_ => SkipPendingUpdate());

        public RelayCommand OpenUpdatePageCommand =>
            _openUpdatePageCommand ??= new RelayCommand(_ => OpenUpdatePage());

        private RelayCommand? _simulateUpdateCommand;

        /// <summary>Diagnostics only: check against the local test feed (tools\make-test-update.ps1).</summary>
        public RelayCommand SimulateUpdateCommand =>
            _simulateUpdateCommand ??= new RelayCommand(_ => StartUpdateTest());

        public bool HasUpdate => _pendingUpdate != null;

        public string UpdateAvailableVersion => _pendingUpdate?.Version ?? string.Empty;

        public string UpdateReleaseNotes => _pendingUpdate?.Notes ?? string.Empty;

        public bool HasUpdateReleaseNotes => !string.IsNullOrWhiteSpace(UpdateReleaseNotes);

        public bool IsUpdateBusy => _isUpdateBusy;

        public double UpdateProgressPercent
        {
            get => _updateProgressPercent;
            private set
            {
                if (Math.Abs(_updateProgressPercent - value) < 0.5)
                {
                    return;
                }

                _updateProgressPercent = value;
                OnPropertyChanged(nameof(UpdateProgressPercent));
            }
        }

        public bool AutoUpdateCheckEnabled
        {
            get => _updateService.AutoCheckEnabled;
            set
            {
                if (_updateService.AutoCheckEnabled == value)
                {
                    return;
                }

                _updateService.AutoCheckEnabled = value;
                OnPropertyChanged(nameof(AutoUpdateCheckEnabled));
            }
        }

        public string InstalledVersionText => AppVersion.InformationalVersion;

        public string UpdateStatusText => _updateState switch
        {
            UpdateState.Checking => L("UpdateStatusChecking"),
            UpdateState.UpToDate => string.Format(L("UpdateStatusUpToDate"), _updateStateArgument),
            UpdateState.Available => string.Format(L("UpdateStatusAvailable"), _updateStateArgument),
            UpdateState.Downloading => string.Format(L("UpdateStatusDownloading"), _updateStateArgument),
            UpdateState.Ready => string.Format(L("UpdateStatusReady"), _updateStateArgument),
            UpdateState.Failed => string.Format(L("UpdateStatusFailed"), _updateStateArgument),
            UpdateState.Blocked => L("UpdateStatusBlocked"),
            _ => L("UpdateStatusIdle")
        };

        public string UpdateCheckButtonText => L("UpdateCheckButton");
        public string UpdateApplyButtonText => L("UpdateApplyButton");
        public string UpdateSkipButtonText => L("UpdateSkipButton");
        public string UpdateOpenPageButtonText => L("UpdateOpenPageButton");
        public string UpdateAutoCheckLabel => L("UpdateAutoCheckLabel");
        public string UpdateNotesTitle => L("UpdateNotesTitle");

        private string L(string key) => _localizationState.Get(Language, key);

        /// <summary>Runs the once-a-day silent check (called after the launcher window is shown).</summary>
        public void StartAutomaticUpdateCheck()
        {
            if (!_updateService.ShouldAutoCheck())
            {
                return;
            }

            CheckForUpdates(force: false);
        }

        /// <summary>
        /// Diagnostics hook: points the updater at the local test feed produced by
        /// <c>tools\make-test-update.ps1</c> and checks immediately.
        /// </summary>
        public void StartUpdateTest()
        {
            var feed = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "IconGrid", "update-test", "latest.json");

            if (!File.Exists(feed))
            {
                SetUpdateState(UpdateState.Failed,
                    "Run tools\\make-test-update.ps1 first (expected " + feed + ")");
                return;
            }

            UpdateService.FeedOverride = feed;
            CheckForUpdates(force: true);
        }

        private void CheckForUpdates(bool force)
        {
            if (_isUpdateBusy)
            {
                return;
            }

            _ = CheckForUpdatesAsync(force);
        }

        private void OpenUpdatePage()
        {
            try
            {
                var url = _pendingUpdate?.ReleasePageUrl;
                if (string.IsNullOrWhiteSpace(url))
                {
                    url = "https://github.com/Maxithx/IconGrid/releases";
                }

                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // Opening the browser must never break the page.
            }
        }

        private async Task CheckForUpdatesAsync(bool force)
        {
            _isUpdateBusy = true;
            SetUpdateState(UpdateState.Checking, string.Empty);
            OnPropertyChanged(nameof(IsUpdateBusy));

            try
            {
                var allowPrerelease = SemVer.TryParse(AppVersion.InformationalVersion, out var installed)
                                      && installed.IsPrerelease;

                var result = await _updateService
                    .CheckAsync(AppVersion.InformationalVersion, allowPrerelease, force)
                    .ConfigureAwait(true);

                _pendingUpdate = result;
                SetUpdateState(
                    result == null ? UpdateState.UpToDate : UpdateState.Available,
                    result?.Version ?? AppVersion.InformationalVersion);
            }
            catch (Exception ex)
            {
                SetUpdateState(UpdateState.Failed, ex.Message);
            }
            finally
            {
                _isUpdateBusy = false;
                RaiseUpdateStateChanged();
            }
        }

        private async Task ApplyUpdateAsync()
        {
            if (_pendingUpdate == null || _isUpdateBusy)
            {
                return;
            }

            // Never replace files while the in-game overlay is running.
            if (IsOverlayOpen)
            {
                SetUpdateState(UpdateState.Blocked, string.Empty);
                return;
            }

            var update = _pendingUpdate;
            _isUpdateBusy = true;
            OnPropertyChanged(nameof(IsUpdateBusy));

            try
            {
                var progress = new Progress<double>(value =>
                {
                    UpdateProgressPercent = value * 100d;
                    SetUpdateState(UpdateState.Downloading,
                        ((int)Math.Round(value * 100d)).ToString());
                });

                var package = await _updateService.DownloadAsync(update, progress).ConfigureAwait(true);

                var script = Path.Combine(AppContext.BaseDirectory, "Tools", "IconGridUpdate.ps1");
                if (!File.Exists(script))
                {
                    SetUpdateState(UpdateState.Failed, script);
                    return;
                }

                var arguments =
                    "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" " +
                    "-InstallDir \"" + AppContext.BaseDirectory.TrimEnd('\\') + "\" " +
                    "-Source \"" + package.StagingDirectory + "\" " +
                    "-RestartExe \"" + Path.Combine(AppContext.BaseDirectory, "IconGrid.exe") + "\"";

                Process.Start(new ProcessStartInfo("powershell.exe", arguments)
                {
                    UseShellExecute = true,
                    Verb = "runas",           // replacing files under Program Files needs admin
                    WindowStyle = ProcessWindowStyle.Hidden
                });

                SetUpdateState(UpdateState.Ready, update.Version);

                // The launcher must exit so the updater can replace the files it has loaded.
                System.Windows.Application.Current?.Shutdown();
            }
            catch (Exception ex)
            {
                SetUpdateState(UpdateState.Failed, ex.Message);
            }
            finally
            {
                _isUpdateBusy = false;
                OnPropertyChanged(nameof(IsUpdateBusy));
            }
        }

        private void SkipPendingUpdate()
        {
            if (_pendingUpdate == null)
            {
                return;
            }

            _updateService.SkippedVersion = _pendingUpdate.Version;
            _pendingUpdate = null;
            SetUpdateState(UpdateState.Idle, string.Empty);
            RaiseUpdateStateChanged();
        }

        private void SetUpdateState(UpdateState state, string argument)
        {
            _updateState = state;
            _updateStateArgument = argument ?? string.Empty;
            OnPropertyChanged(nameof(UpdateStatusText));
        }

        private void RaiseUpdateStateChanged()
        {
            OnPropertyChanged(nameof(HasUpdate));
            OnPropertyChanged(nameof(UpdateAvailableVersion));
            OnPropertyChanged(nameof(UpdateReleaseNotes));
            OnPropertyChanged(nameof(HasUpdateReleaseNotes));
        }
    }
}
