using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace IconGrid.ViewModels.Settings
{
    /// <summary>
    /// Screenshot shown at the bottom of an expanded help card (for example the launcher
    /// expanded and collapsed on the Startside card). <see cref="Source"/> is a pack URI for
    /// an embedded resource (see the Resource items in IconGrid.csproj).
    /// </summary>
    public sealed class HelpImage
    {
        public HelpImage(string caption, string source)
        {
            Caption = caption;
            Source = source;
        }

        /// <summary>Localized caption printed under the image.</summary>
        public string Caption { get; }

        /// <summary>Pack URI of the embedded image.</summary>
        public string Source { get; }
    }

    /// <summary>
    /// One expandable hero card on the Help page. Each topic describes a page from the
    /// settings sidebar, so the Help page mirrors the navigation and can grow one card at a
    /// time. Text is pulled from the localization dictionaries, which means the same card
    /// object is re-localized in place when the language changes; updating the strings
    /// instead of rebuilding the collection keeps the expand/collapse state.
    /// </summary>
    public sealed class HelpTopic : INotifyPropertyChanged
    {
        private string _title;
        private string _summary;
        private string _body;
        private IReadOnlyList<HelpImage> _images = Array.Empty<HelpImage>();
        private bool _isExpanded;

        public HelpTopic(string key, string title, string summary, string body)
        {
            Key = key;
            _title = title;
            _summary = summary;
            _body = body;
        }

        /// <summary>Stable identity of the topic (the page it documents).</summary>
        public string Key { get; }

        public string Title
        {
            get => _title;
            set => SetField(ref _title, value);
        }

        /// <summary>One-line description shown in the collapsed header.</summary>
        public string Summary
        {
            get => _summary;
            set => SetField(ref _summary, value);
        }

        /// <summary>Bullet list shown when the card is expanded.</summary>
        public string Body
        {
            get => _body;
            set => SetField(ref _body, value);
        }

        /// <summary>
        /// Optional screenshots shown below the body. Empty for most cards; the Startside
        /// card uses it to show the launcher expanded and collapsed.
        /// </summary>
        public IReadOnlyList<HelpImage> Images
        {
            get => _images;
            set => SetField(ref _images, value);
        }

        public bool IsExpanded
        {
            get => _isExpanded;
            set => SetField(ref _isExpanded, value);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (Equals(field, value))
                return;

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
