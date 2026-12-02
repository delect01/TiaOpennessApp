using System.Windows;
using System.Windows.Media;

namespace TiaOpennessApp.Wpf
{
    /// <summary>
    /// Status colours from the Windows 11 (Fluent) theme, so they stay readable in light and dark mode.
    /// For elements that live on screen, prefer <see cref="Set"/>: it follows a theme change at run time.
    /// </summary>
    public static class ThemeBrushes
    {
        public const string ErrorKey = "SystemFillColorCriticalBrush";
        public const string WarningKey = "SystemFillColorCautionBrush";
        public const string SuccessKey = "SystemFillColorSuccessBrush";
        public const string NormalKey = "TextFillColorPrimaryBrush";

        public static Brush Error => Find(ErrorKey, Brushes.DarkRed);
        public static Brush Warning => Find(WarningKey, Brushes.DarkOrange);
        public static Brush Success => Find(SuccessKey, Brushes.DarkGreen);
        public static Brush Normal => Find(NormalKey, SystemColors.ControlTextBrush);

        /// <summary>Binds the element's foreground to a theme brush key (live: follows light/dark changes).</summary>
        public static void Set(FrameworkElement element, string key) =>
            // Control.Foreground and TextBlock.Foreground are both TextElement.Foreground.
            element.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, key);

        private static Brush Find(string key, Brush fallback) =>
            Application.Current?.TryFindResource(key) as Brush ?? fallback;
    }
}
