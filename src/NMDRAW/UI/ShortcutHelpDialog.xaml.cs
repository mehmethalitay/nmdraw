using System.Windows;
using System.Windows.Input;

namespace NMDRAW.UI
{
    public partial class ShortcutHelpDialog : Window
    {
        public ShortcutHelpDialog()
        {
            InitializeComponent();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape || e.Key == Key.F1 || e.Key == Key.Enter)
            {
                Close();
                e.Handled = true;
            }
        }
    }
}
