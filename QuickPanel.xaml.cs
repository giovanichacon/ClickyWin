using System.Windows;
using System.Windows.Controls;
using ClickyWindows.Helpers;
using ClickyWindows.Models;
using ClickyWindows.Services;
using ClickyWindows.Settings;

namespace ClickyWindows;

/// <summary>
/// Small panel above the tray icon (left click): status, shortcuts, the last question and
/// answer with a Copy button, recent dictations (click to copy) and a tutor-mode toggle.
/// Closes when it loses focus, like the macOS menu-bar panel.
/// </summary>
public partial class QuickPanel : Window
{
    private readonly AppSettings _settings;
    private readonly Action _openSettings;
    private readonly Action _quit;
    private readonly Func<string?> _repeatBlocker;
    private readonly Action<string> _repeat;
    private string _answer = "", _question = "", _model = "";
    private AppState _state;
    private bool _tray;

    public sealed record DictationItem(string Text, string Meta, string Full);

    /// <summary>When focus loss last closed the panel (a click on the notch deactivates it first).</summary>
    public DateTime HiddenAt { get; private set; }

    public QuickPanel(AppSettings settings, Action openSettings, Action quit, Func<string?> repeatBlocker, Action<string> repeat)
    {
        InitializeComponent();
        _settings = settings;
        _openSettings = openSettings;
        _quit = quit;
        _repeat = repeat;
        _repeatBlocker = repeatBlocker;
        SizeChanged += (_, _) => Place();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Hide(); };
        Deactivated += (_, _) => { HiddenAt = DateTime.UtcNow; Hide(); };
        Localize();
        SetState(AppState.Idle);
        SetAnswer("", "", "");
        SetDictations([]);
    }

    public void Localize()
    {
        AnswerLabel.Text = L.PanelLastAnswer;
        MoreButton.Content = L.More;
        SettingsButton.Content = L.MenuSettings.TrimEnd('…');
        QuitButton.Content = L.MenuQuit;
        RepeatButton.Content = L.AskAgain;
        ClosePanel.ToolTip = L.Es ? "Cerrar" : "Close";
        System.Windows.Automation.AutomationProperties.SetName(ClosePanel, (string)ClosePanel.ToolTip);
        TutorBox.Content = L.TutorOption.Title;
        TutorBox.ToolTip = L.TutorOption.Desc;
        TutorBox.IsChecked = _settings.TutorMode;
    }

    public void SetShortcuts(string ask, string dictate, string write, string prompt)
    {
        HoldText.Text = L.HoldToTalk(ask) + ".";
        ShortcutsText.Text = L.PanelShortcuts(dictate, write, prompt);
    }

    public void SetState(AppState state)
    {
        _state = state;
        StatusText.Text = "● " + (state switch
        {
            AppState.Listening => L.PanelListening,
            AppState.Processing => L.PanelThinking,
            AppState.Speaking => L.PanelSpeaking,
            _ => !_settings.HasRequiredKeys ? L.MenuSettings :
                 _answer.Length > 0 && _model.Length > 0 ? L.AgentDone.TrimEnd('.') : L.PanelReady
        });
        StatusText.Foreground = (System.Windows.Media.Brush)FindResource(
            !_settings.HasRequiredKeys ? "Warning" : state == AppState.Idle ? "Success" : "AccentText");
        var reason = _repeatBlocker();
        RepeatButton.IsEnabled = _question.Length > 0 && _model.Length > 0 && state == AppState.Idle && reason == null;
        RepeatButton.ToolTip = RepeatButton.IsEnabled ? _question : reason ?? (_model.Length == 0 ? L.PanelNoAnswer : StatusText.Text);
    }

    public void SetAnswer(string question, string answer, string model)
    {
        _question = question;
        _answer = answer;
        _model = model;
        QuestionText.Text = model.Length > 0 ? $"{L.YouAsked} “{question}”" : question;
        QuestionText.Visibility = question.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AnswerText.Text = answer.Length > 0 ? answer : L.PanelNoAnswer;
        AnswerText.ScrollToHome();
        ModeTag.Visibility = answer.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AnswerMode.Text = model.Length > 0 ? L.Mode(ShortcutAction.Ask) : L.TabAgent;
        ModelTag.Visibility = model.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AnswerModel.Text = SetupWindow.DisplayModelName(model);
        CopyAnswerButton.IsEnabled = answer.Length > 0;
        CopyAnswerButton.ToolTip = answer.Length > 0 ? null : L.PanelNoAnswer;
        CopyAnswerButton.Content = L.PanelCopy;
        SetState(_state);
    }

    public void SetDictations(IEnumerable<DictationEntry> entries)
    {
        DictationList.ItemsSource = entries
            .Select(e => new DictationItem(
                $"{L.Mode(e.Mode switch { DictationMode.Write => ShortcutAction.Write, DictationMode.Prompt => ShortcutAction.Prompt, _ => ShortcutAction.Dictate })} · {e.App}   {e.Text.ReplaceLineEndings(" ")}",
                $"{e.At:HH:mm}", e.Text))
            .ToList();
        DictationsLabel.Text = DictationList.Items.Count > 0 ? L.PanelDictations :
            L.Es ? "Aún no hay dictados" : "No recent dictations";
    }

    public void ShowNearTray() => Open(true, "");

    public void ShowBelow(System.Windows.Point anchor, string section) => Open(false, section, anchor.Y);

    private void Open(bool tray, string section, double top = 0)
    {
        _tray = tray;
        var area = SystemParameters.WorkArea;
        Top = Math.Max(area.Top, top - 6);
        MaxHeight = area.Bottom - Top - 4;
        Drawer.Visibility = section == "more" ? Visibility.Visible : Visibility.Collapsed;
        Localize();
        SetAnswer(_question, _answer, _model);
        Show();
        UpdateLayout();
        Place();
        Activate();
        if (section == "history") Scroll.ScrollToEnd();
        else Scroll.ScrollToHome();
    }

    private void Place()
    {
        if (!IsVisible) return;
        var area = SystemParameters.WorkArea;
        Left = Math.Max(area.Left, area.Right - ActualWidth - (_tray ? 4 : 36));
        if (_tray) Top = area.Bottom - ActualHeight - 4;
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        Drawer.Visibility = Drawer.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        Scroll.ScrollToHome();
    }

    private void OnRepeat(object sender, RoutedEventArgs e)
    {
        SetState(_state);
        if (RepeatButton.IsEnabled) _repeat(_question);
    }

    private void OnCopyAnswer(object sender, RoutedEventArgs e)
    {
        if (_answer.Length > 0 && TextInserter.SetClipboardText(_answer))
            CopyAnswerButton.Content = L.PanelCopied;
    }

    private void OnDictationPicked(object sender, SelectionChangedEventArgs e)
    {
        if (DictationList.SelectedItem is DictationItem item && TextInserter.SetClipboardText(item.Full))
        {
            DictationsLabel.Text = L.PanelCopied.ToUpperInvariant();
            DictationList.SelectedItem = null;
        }
    }

    private void OnTutorToggled(object sender, RoutedEventArgs e)
    {
        _settings.TutorMode = TutorBox.IsChecked == true;
        try { _settings.Save(); }
        catch (Exception ex) { Logger.Log($"[Panel] Could not save tutor mode: {ex.Message}"); }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Hide();

    private void OnQuit(object sender, RoutedEventArgs e)
    {
        Hide();
        _quit();
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        Hide();
        _openSettings();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (DictationList.Items.Count > 0) DictationsLabel.Text = L.PanelDictations;
    }
}
