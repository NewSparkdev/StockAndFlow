using System.Windows;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>Asks for one line of text. The desktop stand-in for the phone's prompt box.</summary>
    public partial class TextPromptDialog : Window
    {
        public TextPromptDialog()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                Input.Focus();
                Input.SelectAll();
            };
        }

        /// <summary>The text entered, or null when the user cancelled.</summary>
        public static string? Ask(Window? owner, string title, string message,
            string accept = "OK", string? example = null, string? initial = null)
        {
            var dialog = new TextPromptDialog { Title = title, Owner = owner };
            dialog.MessageText.Text = message;
            dialog.AcceptButton.Content = accept;
            dialog.Input.Text = initial ?? string.Empty;
            dialog.HintText.Text = string.IsNullOrEmpty(example) ? string.Empty : $"For example: {example}";
            dialog.HintText.Visibility = string.IsNullOrEmpty(example) ? Visibility.Collapsed : Visibility.Visible;
            if (owner == null)
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            return dialog.ShowDialog() == true ? dialog.Input.Text : null;
        }

        private void OnAccept(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}
