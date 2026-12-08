using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TriggerPoint.Core.Services;

namespace TriggerPoint.UI.Views;

public partial class TypingSpeedTestDialog : Window
{
    private readonly Stopwatch _stopwatch = new();
    private readonly DispatcherTimer _liveTimer;
    private int _passageIndex;
    private string _currentPassage = string.Empty;
    private bool _isCompleted;

    public int MeasuredWpm { get; private set; }

    public TypingSpeedTestDialog()
    {
        InitializeComponent();
        DataObject.AddPastingHandler(TypingInputBox, OnTypingInputPasting);

        _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _liveTimer.Tick += (_, _) => UpdateLiveStats();

        _passageIndex = TypingSpeedCalculator.Passages.Count > 0
            ? Random.Shared.Next(TypingSpeedCalculator.Passages.Count)
            : 0;
        _currentPassage = TypingSpeedCalculator.GetPassage(_passageIndex);

        RenderPassageHighlights(string.Empty);
        UpdateLiveStats();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        TypingInputBox.Focus();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private static void OnTypingInputPasting(object sender, DataObjectPastingEventArgs e)
    {
        e.CancelCommand();
    }

    private void TypingInputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isCompleted) return;

        string typed = TypingInputBox.Text ?? string.Empty;
        if (typed.Length == 0)
        {
            _stopwatch.Reset();
            _liveTimer.Stop();
            RenderPassageHighlights(typed);
            UpdateLiveStats();
            return;
        }

        if (!_stopwatch.IsRunning)
        {
            _stopwatch.Start();
            _liveTimer.Start();
        }

        if (typed.Length >= _currentPassage.Length)
        {
            _stopwatch.Stop();
            _liveTimer.Stop();
            _isCompleted = true;
            TypingInputBox.IsReadOnly = true;

            var finalResult = TypingSpeedCalculator.Calculate(_currentPassage, typed, _stopwatch.Elapsed);
            MeasuredWpm = finalResult.EffectiveWpm;

            ResultHeadlineText.Text = $"Test Complete — {MeasuredWpm} WPM (Net)";
            ResultDetailsText.Text = $"Gross: {finalResult.GrossWpm:0.#} WPM  •  Accuracy: {finalResult.AccuracyPercent:0.#}%  •  Time: {finalResult.ElapsedSeconds:0.0}s";
            ResultSummaryBorder.Visibility = Visibility.Visible;

            ApplyBtn.Content = $"Apply {MeasuredWpm} WPM";
            ApplyBtn.IsEnabled = true;
            ApplyBtn.Focus();
        }

        RenderPassageHighlights(typed);
        UpdateLiveStats();
    }

    private void UpdateLiveStats()
    {
        string typed = TypingInputBox?.Text ?? string.Empty;
        var result = TypingSpeedCalculator.Calculate(_currentPassage, typed, _stopwatch.Elapsed);

        if (LiveWpmText != null)
        {
            LiveWpmText.Text = _stopwatch.Elapsed > TimeSpan.Zero && typed.Length > 0
                ? $"{Math.Round(result.NetWpm):0} WPM"
                : "0 WPM";
        }

        if (LiveAccuracyText != null)
        {
            LiveAccuracyText.Text = $"{result.AccuracyPercent:0.#}%";
        }

        if (LiveElapsedText != null)
        {
            LiveElapsedText.Text = $"{_stopwatch.Elapsed.TotalSeconds:0.0}s";
        }

        if (TypingProgressBar != null)
        {
            double progress = _currentPassage.Length > 0
                ? Math.Clamp((double)typed.Length / _currentPassage.Length * 100.0, 0.0, 100.0)
                : 0.0;
            TypingProgressBar.Value = progress;
        }
    }

    private void RenderPassageHighlights(string typed)
    {
        if (PassageDisplayText == null) return;

        PassageDisplayText.Inlines.Clear();
        var states = TypingSpeedCalculator.ClassifyCharacters(_currentPassage, typed);
        if (states.Length == 0) return;

        int runStart = 0;
        var currentState = states[0];

        for (int i = 1; i <= states.Length; i++)
        {
            if (i == states.Length || states[i] != currentState)
            {
                PassageDisplayText.Inlines.Add(CreateStyledRun(_currentPassage[runStart..i], currentState));
                if (i < states.Length)
                {
                    runStart = i;
                    currentState = states[i];
                }
            }
        }
    }

    private Run CreateStyledRun(string segment, TypingCharacterState state)
    {
        var run = new Run(segment);
        switch (state)
        {
            case TypingCharacterState.Correct:
                if (TryFindResource("SuccessBrush") is Brush successBrush)
                    run.Foreground = successBrush;
                break;

            case TypingCharacterState.Incorrect:
                if (TryFindResource("ErrorBrush") is Brush errorBrush)
                    run.Foreground = errorBrush;
                if (TryFindResource("ErrorSubtleBrush") is Brush errorBgBrush)
                    run.Background = errorBgBrush;
                break;

            case TypingCharacterState.Current:
                if (TryFindResource("TextPrimaryBrush") is Brush primaryBrush)
                    run.Foreground = primaryBrush;
                if (TryFindResource("AccentSubtleBrush") is Brush accentBgBrush)
                    run.Background = accentBgBrush;
                run.TextDecorations = TextDecorations.Underline;
                break;

            case TypingCharacterState.Pending:
            default:
                if (TryFindResource("TextSecondaryBrush") is Brush secondaryBrush)
                    run.Foreground = secondaryBrush;
                break;
        }

        return run;
    }

    private void ResetTest(bool nextPassage)
    {
        _stopwatch.Reset();
        _liveTimer.Stop();
        _isCompleted = false;
        MeasuredWpm = 0;

        if (nextPassage)
        {
            _passageIndex = TypingSpeedCalculator.GetNextPassageIndex(_passageIndex);
            _currentPassage = TypingSpeedCalculator.GetPassage(_passageIndex);
        }

        TypingInputBox.IsReadOnly = false;
        TypingInputBox.Text = string.Empty;

        ResultSummaryBorder.Visibility = Visibility.Collapsed;
        ApplyBtn.Content = "Apply WPM";
        ApplyBtn.IsEnabled = false;

        RenderPassageHighlights(string.Empty);
        UpdateLiveStats();
        TypingInputBox.Focus();
    }

    private void NewPassageBtn_Click(object sender, RoutedEventArgs e) => ResetTest(nextPassage: true);

    private void RestartBtn_Click(object sender, RoutedEventArgs e) => ResetTest(nextPassage: false);

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_isCompleted) return;
        DialogResult = true;
        Close();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
            Close();
        }
        else if (e.Key == Key.Enter && _isCompleted && ApplyBtn.IsEnabled)
        {
            e.Handled = true;
            DialogResult = true;
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _liveTimer.Stop();
        _stopwatch.Stop();
        base.OnClosed(e);
    }
}
