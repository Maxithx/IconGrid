using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using IconGrid.ViewModels.Settings;

namespace IconGrid.ViewModels
{
    /// <summary>
    /// Help page content. The page shows one expandable hero card per settings sidebar page,
    /// so a new feature means one entry in <see cref="HelpTopicDefinitions"/> plus its
    /// localization keys - no new XAML.
    /// </summary>
    public partial class MainViewModel
    {
        private readonly ObservableCollection<HelpTopic> _helpTopics = new();

        public ObservableCollection<HelpTopic> HelpTopics => _helpTopics;

        /// <summary>
        /// Topic order and the localization keys behind every card. Bodies may combine
        /// several existing help fragments (joined with a newline) so the same text is not
        /// duplicated between the page cards.
        /// </summary>
        private static readonly (string Key, string TitleKey, string SummaryKey, string[] BodyKeys)[] HelpTopicDefinitions =
        {
            ("Home", "HomeTitle", "HelpTopicHomeSummary", new[] { "HelpLauncher", "HelpMultiMonitor", "HelpTheme" }),
            ("Shortcuts", "ShortcutsTitle", "HelpTopicShortcutsSummary", new[] { "HelpDragDrop" }),
            ("Layout", "LayoutTitle", "HelpTopicLayoutSummary", new[] { "HelpLayouts" }),
            ("Hardware", "HardwareNavTitle", "HelpTopicHardwareSummary", new[] { "HelpSensors" }),
            ("Cleanup", "CleanupNavTitle", "HelpTopicCleanupSummary", new[] { "HelpTopicCleanupBody" }),
            ("GamingOverlay", "HomeGamingOverlayOverviewTitle", "HelpTopicOverlaySummary", new[] { "HelpTopBar" }),
            ("SkinStudio", "SkinStudioNavTitle", "HelpTopicSkinStudioSummary", new[] { "HelpTopicSkinStudioBody" }),
            ("About", "AboutTitle", "HelpTopicAboutSummary", new[] { "HelpTopicAboutBody" }),
            ("Troubleshooting", "HelpTroubleshootingTitle", "HelpTopicTroubleshootingSummary", new[] { "HelpMoreTips" }),
        };

        /// <summary>
        /// Creates the cards on first use and re-localizes them afterwards. Existing card
        /// instances are updated in place so the user's expanded cards stay open when the
        /// language switches.
        /// </summary>
        private void RefreshHelpTopics()
        {
            var language = Language;

            for (var index = 0; index < HelpTopicDefinitions.Length; index++)
            {
                var definition = HelpTopicDefinitions[index];
                var title = _localizationState.Get(language, definition.TitleKey);
                var summary = _localizationState.Get(language, definition.SummaryKey);
                var body = BuildHelpBody(language, definition.BodyKeys);

                // Find an existing card by key: the order can change between versions.
                HelpTopic? existing = null;
                foreach (var topic in _helpTopics)
                {
                    if (string.Equals(topic.Key, definition.Key, StringComparison.Ordinal))
                    {
                        existing = topic;
                        break;
                    }
                }

                if (existing == null)
                {
                    _helpTopics.Insert(Math.Min(index, _helpTopics.Count), new HelpTopic(definition.Key, title, summary, body));
                    continue;
                }

                existing.Title = title;
                existing.Summary = summary;
                existing.Body = body;
            }

            ApplyHelpImages(language);
        }

        /// <summary>
        /// Screenshots for the Startside card: the launcher expanded and collapsed. Embedded
        /// resources, so they render from the exe alone (see IconGrid.csproj).
        /// </summary>
        private const string LauncherExpandedScreenshot = "/IconGrid;component/Assets/helppage/main_launcher.png";
        private const string LauncherCollapsedScreenshot = "/IconGrid;component/Assets/helppage/main_launcher_kollapse.png";

        private void ApplyHelpImages(string language)
        {
            HelpTopic? home = null;
            foreach (var topic in _helpTopics)
            {
                if (string.Equals(topic.Key, "Home", StringComparison.Ordinal))
                {
                    home = topic;
                    break;
                }
            }

            if (home == null)
                return;

            // Assigned on every refresh so the captions follow the language; the list instance
            // only changes when the language does, which keeps the visuals stable.
            home.Images = new[]
            {
                new HelpImage(
                    _localizationState.Get(language, "HelpHomeLauncherExpandedCaption"),
                    LauncherExpandedScreenshot),
                new HelpImage(
                    _localizationState.Get(language, "HelpHomeLauncherCollapsedCaption"),
                    LauncherCollapsedScreenshot),
            };
        }

        private string BuildHelpBody(string language, IReadOnlyList<string> bodyKeys)
        {
            if (bodyKeys.Count == 1)
                return _localizationState.Get(language, bodyKeys[0]);

            var parts = new List<string>(bodyKeys.Count);
            foreach (var key in bodyKeys)
            {
                var text = _localizationState.Get(language, key);
                if (!string.IsNullOrWhiteSpace(text))
                    parts.Add(text);
            }

            return string.Join(Environment.NewLine, parts);
        }
    }
}
