using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace NMDRAW.UI.Controls
{
    public partial class CommandLineBox : UserControl
    {
        private const double CompactHeight = 56.0;
        private const double ExpandedHeight = 220.0;
        private const double MaxHistoryHeight = 420.0;

        private readonly List<string> _logLines = new List<string>();
        private readonly List<string> _inputHistory = new List<string>();
        private int _historyIndex = -1;
        private bool _isExpanded;

        public event EventHandler<string> CommandSubmitted;
        public event EventHandler EscapePressed;

        public bool AllowSpaceInInput { get; set; }

        public CommandLineBox()
        {
            InitializeComponent();
            AppendLog("NMDRAW 2D CAD hazır (Kısayol Rehberi: F1).");
            AppendLog("Çizim: L, PL, REC, A, C, T, DLI | Düzenleme: M, CO, RO, MI, SC, SCX, O, TR, EX, F, AR, NEST, MHA, MA, BR, X, PE, TXTEXP, OVERKILL.");
        }

        public void SetPrompt(string prompt)
        {
            PromptLabel.Text = string.IsNullOrWhiteSpace(prompt) ? "Komut:" : prompt;
        }

        public void AppendLog(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            _logLines.Add(message);
            if (_logLines.Count > 200)
                _logLines.RemoveAt(0);

            var sb = new StringBuilder();
            for (int i = 0; i < _logLines.Count; i++)
            {
                if (i > 0) sb.AppendLine();
                sb.Append(_logLines[i]);
            }
            HistoryText.Text = sb.ToString();
            HistoryScroll.ScrollToEnd();
        }

        public bool HasInputFocus => InputBox.IsKeyboardFocused;

        public string CurrentText
        {
            get => InputBox.Text;
            set => InputBox.Text = value ?? string.Empty;
        }

        public void FocusAndAppendChar(string text)
        {
            if (!InputBox.IsKeyboardFocused)
            {
                InputBox.Focus();
                InputBox.Text += text;
                InputBox.CaretIndex = InputBox.Text.Length;
            }
        }

        public void ClearInput()
        {
            InputBox.Clear();
        }

        private void ResizeGripThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            // Yukarı sürükleme (e.VerticalChange < 0) geçmiş yüksekliğini büyütür
            double current = HistoryRow.Height.Value;
            double next = Math.Max(0.0, Math.Min(MaxHistoryHeight, current - e.VerticalChange));
            SetHistoryHeight(next);
        }

        public void ToggleExpand()
        {
            if (_isExpanded || HistoryRow.Height.Value > 110.0)
                SetHistoryHeight(CompactHeight);
            else
                SetHistoryHeight(ExpandedHeight);
        }

        private void BtnToggleExpand_Click(object sender, RoutedEventArgs e)
        {
            ToggleExpand();
        }

        public void SetHistoryHeight(double heightPx)
        {
            double clamped = Math.Max(0.0, Math.Min(MaxHistoryHeight, heightPx));
            HistoryRow.Height = new GridLength(clamped);
            HistoryScroll.Visibility = clamped < 8.0 ? Visibility.Collapsed : Visibility.Visible;
            _isExpanded = clamped >= 120.0;
            BtnToggleExpand.Content = _isExpanded ? "▼ Daralt" : "▲ Genişlet";
            HistoryScroll.ScrollToEnd();
        }

        private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter || (e.Key == Key.Space && !AllowSpaceInInput))
            {
                string submitted = AllowSpaceInInput ? InputBox.Text : InputBox.Text.Trim();
                if (!string.IsNullOrEmpty(submitted))
                {
                    _inputHistory.Add(submitted);
                    _historyIndex = _inputHistory.Count;
                }
                InputBox.Clear();
                CommandSubmitted?.Invoke(this, submitted);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                InputBox.Clear();
                EscapePressed?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
            }
            else if (e.Key == Key.Up && _inputHistory.Count > 0)
            {
                _historyIndex = Math.Max(0, _historyIndex - 1);
                InputBox.Text = _inputHistory[_historyIndex];
                InputBox.CaretIndex = InputBox.Text.Length;
                e.Handled = true;
            }
            else if (e.Key == Key.Down && _inputHistory.Count > 0)
            {
                _historyIndex = Math.Min(_inputHistory.Count, _historyIndex + 1);
                InputBox.Text = _historyIndex < _inputHistory.Count ? _inputHistory[_historyIndex] : string.Empty;
                InputBox.CaretIndex = InputBox.Text.Length;
                e.Handled = true;
            }
        }
    }
}
