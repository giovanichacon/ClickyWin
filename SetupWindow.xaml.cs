using System.Globalization;
using System.Reflection;
using System.Windows.Automation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using FontFamily = System.Windows.Media.FontFamily;
using System.Windows.Threading;
using ClickyWindows.Helpers;
using ClickyWindows.Services;
using ClickyWindows.Settings;

namespace ClickyWindows;

/// <summary>
/// First-run and tray "Settings…" window, in tabs: API keys (with Test buttons); voice, speed and
/// microphone (live level meter); shortcuts (recorded through the keyboard hook, so modifier-only
/// combos like Ctrl+Win work); dictation (cleanup, learning, dictionary); general options.
/// Keys left empty keep the saved value.
/// </summary>
public partial class SetupWindow : Window
{
    private static readonly (string id, string name)[] Models =
    [
        ("claude-haiku-5-5", "Haiku 5.5  ($)"),
        ("claude-sonnet-5-6", "Sonnet 5.6  ($$)"),
        ("claude-opus-5-6", "Opus 5.6  ($$$)"),
        ("claude-opus-5-5", "Opus 5.5  ($$$)"), // kept: 5.6 needs 30-day data retention
    ];

    private const string OffValue = "Off";

    private readonly AppSettings _settings;
    private readonly KeyboardHookService? _keys;
    private readonly MicLevelMeter _meter = new();
    private readonly DispatcherTimer _meterTimer;
    private int _meterGeneration;
    private int _voiceGeneration;
    private bool _voiceListIsElevenLabs;
    private bool _loaded;

    // Shortcut text per action ("Off" = disabled), shown in the matching box
    private readonly Dictionary<ShortcutAction, string> _shortcuts = new();
    private readonly Dictionary<ShortcutAction, Border> _shortcutBoxes;

    public SetupWindow(AppSettings settings, KeyboardHookService? keys = null)
    {
        InitializeComponent();
        _settings = settings;
        _keys = keys;
        _shortcutBoxes = new()
        {
            [ShortcutAction.Ask] = AskBox,
            [ShortcutAction.Dictate] = DictateBox,
            [ShortcutAction.Write] = WriteBox,
            [ShortcutAction.Prompt] = PromptBox,
        };

        Title = L.SetupTitle;
        HeaderTitle.Text = L.MenuSettings.TrimEnd('…');
        // Windows 11 draws the rounded border itself; the XAML border is the Windows 10 fallback
        SourceInitialized += (_, _) => { if (MacChrome.Apply(this)) Frame.BorderThickness = new Thickness(0); };
        KeysTab.Header = L.TabKeys;
        VoiceTab.Header = L.TabVoice;
        ShortcutsTab.Header = L.TabShortcuts;
        DictationTab.Header = L.TabDictation;
        GeneralTab.Header = L.TabGeneral;
        MicTab.Header = L.MicLabel;
        AgentTab.Header = L.TabAgent;
        CursorTab.Header = L.TabCursor;
        WorkGroup.Header = L.GroupWork;
        GeneralGroup.Text = DictationGroup.Text = AgentGroup.Text = CursorGroup.Text = VoiceGroup.Text = L.GroupOptions;
        Tabs.Tag = $"v{Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}";
        AutomationProperties.SetHelpText(GeneralTab, L.SubGeneral);
        AutomationProperties.SetHelpText(KeysTab, L.SubKeys);
        AutomationProperties.SetHelpText(VoiceTab, L.SubVoice);
        AutomationProperties.SetHelpText(MicTab, L.SubMic);
        AutomationProperties.SetHelpText(DictationTab, L.SubDictation);
        AutomationProperties.SetHelpText(ShortcutsTab, L.SubShortcuts);
        AutomationProperties.SetHelpText(AgentTab, L.SubAgent);
        AutomationProperties.SetHelpText(CursorTab, L.SubCursor);
        // General opens first, unless the keys still need entering
        Tabs.SelectedItem = string.IsNullOrEmpty(settings.AnthropicApiKey) ? KeysTab : GeneralTab;
        SaveButton.Content = L.Save;
        CancelButton.Content = L.Cancel;

        // Keys
        IntroText.Text = L.SetupIntro;
        ClaudeLabel.Text = L.KeyClaude;
        AssemblyLabel.Text = L.KeyAssembly;
        ElevenLabel.Text = L.KeyEleven;
        ClaudeTest.Content = AssemblyTest.Content = ElevenTest.Content = L.Test;
        ClaudeStatus.Text = KeyState(settings.AnthropicApiKey);
        AssemblyStatus.Text = KeyState(settings.AssemblyAiApiKey);
        ElevenStatus.Text = KeyState(settings.ElevenLabsApiKey);

        // Voice
        VoiceLabel.Text = L.VoiceLabel;
        VoiceNameLabel.Text = L.VoiceNameLabel;
        PreviewButton.Content = L.Preview;
        VoiceSpeedLabel.Text = L.VoiceSpeedLabel;
        // 0.7–1.2 is the range ElevenLabs accepts; older 0.05 steps snap to the nearest pill
        Fill(VoiceSpeedBox, Math.Round(settings.EffectiveVoiceSpeed, 1).ToString("0.0", CultureInfo.InvariantCulture),
            [.. new[] { 0.7, 0.8, 0.9, 1.0, 1.1, 1.2 }.Select(v => (v.ToString("0.0", CultureInfo.InvariantCulture), $"{v:0.0}×"))]);
        SpeakerLabel.Text = L.SpeakerLabel;
        Fill(SpeakerBox, settings.SpeakerDeviceId, [("", L.MicDefault), .. AudioCaptureService.ListDevices(NAudio.CoreAudioApi.DataFlow.Render)]);
        TestSoundButton.Content = L.TestSound;
        SpeakerHint.Text = L.SpeakerHint;
        Option(CaptionsBox, L.CaptionsLabel);
        CaptionsBox.IsChecked = settings.Captions;
        MicHint.Text = L.MicHint;
        MicGroup.Text = L.MicDevices;
        MicLevelGroup.Text = L.MicLevelGroup;
        Fill(VoiceBox, settings.Voice,
            ("Auto", L.VoiceAuto), ("ElevenLabs", L.VoiceEleven), ("Windows", L.VoiceWindows));
        Fill(MicBox, settings.MicDeviceId, [("", L.MicDefault), .. AudioCaptureService.ListDevices()]);

        // Shortcuts
        TitleAndDesc(AskLabel, L.HotkeyAsk);
        TitleAndDesc(DictateLabel, L.HotkeyDictate);
        TitleAndDesc(WriteLabel, L.HotkeyWrite);
        TitleAndDesc(PromptLabel, L.HotkeyPrompt);
        AskChange.Content = DictateChange.Content = WriteChange.Content = PromptChange.Content = L.HotkeyChange;
        ResetAllButton.Content = L.HotkeyResetAll;
        DictateOff.Content = WriteOff.Content = PromptOff.Content = L.HotkeyOff;
        ShortcutHelp.Text = L.HotkeyHelp;
        SetShortcut(ShortcutAction.Ask, settings.EffectiveHotkey);
        SetShortcut(ShortcutAction.Dictate, settings.EffectiveDictateHotkey);
        SetShortcut(ShortcutAction.Write, settings.EffectiveWriteHotkey);
        SetShortcut(ShortcutAction.Prompt, settings.EffectivePromptHotkey);

        // Dictation
        Option(CleanupBox, L.CleanupLabel);
        CleanupBox.IsChecked = settings.DictationCleanup;
        Option(LearnBox, L.LearnLabel);
        LearnBox.IsChecked = settings.LearnWords;
        Option(RecordBox, L.RecordLabel);
        RecordBox.IsChecked = settings.KeepRecordings;
        ReportButton.Content = L.ReportButton;
        DictionaryLabel.Text = L.DictionaryLabel;
        DictionaryHint.Text = L.DictionaryHint;
        AddWordButton.Content = L.AddWord;
        AddWordPlaceholder.Text = L.AddWordPlaceholder;
        foreach (var word in settings.Dictionary) AddWord(word);

        // General
        ModelLabel.Text = L.ModelLabel;
        EscalationLabel.Text = L.EscalationLabel;
        LanguageLabel.Text = L.LanguageLabel;
        FillModel(ModelBox, settings.EffectivePrimaryModel, Models);
        FillModel(EscalationBox, settings.EffectiveEscalationModel ?? "none",
            [.. Models.Where(m => m.id != "claude-haiku-5-5"), ("none", L.EscalationOff)]);
        Fill(LanguageBox, settings.Language,
            ("Auto", L.LanguageAuto), ("es", "Español"), ("en", "English"));
        CursorColorGroup.Text = L.CursorColorGroup;
        Fill(CursorColorBox, settings.CursorColor.ToUpperInvariant(),
            ("#3380FF", L.ColorBlue), ("#9B6BFF", L.ColorPurple), ("#FF5FA2", L.ColorPink), ("#FF8A3D", L.ColorOrange));
        foreach (ListBoxItem item in CursorColorBox.Items)
            item.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)item.Tag));
        CursorShowGroup.Text = L.CursorShowGroup;
        Fill(CursorShowBox, settings.HideCursor ? "pointing" : settings.AlwaysShowCursor ? "always" : "active",
            ("always", L.CursorAlways), ("active", L.CursorActive), ("pointing", L.CursorPointing));
        Option(HighlightBox, L.ScreenHighlightLabel);
        HighlightBox.IsChecked = settings.ScreenHighlight;
        Option(ShowNotchBox, L.ShowNotchLabel);
        ShowNotchBox.IsChecked = settings.ShowNotch;
        Option(RecordingsBox, L.ShowInRecordingsLabel);
        RecordingsBox.IsChecked = settings.ShowInRecordings;
        Option(CopyAnswersBox, L.CopyAnswersLabel);
        CopyAnswersBox.IsChecked = settings.CopyAnswers;
        Option(TutorBox, L.TutorOption);
        TutorBox.IsChecked = settings.TutorMode;
        Option(AutostartBox, L.AutostartLabel);
        AutostartBox.IsChecked = Autostart.IsEnabled;
        AgentModelLabel.Text = L.AgentModelLabel;
        FillModel(AgentModelBox, settings.EffectiveAgentModel,
            ("claude-opus-5-6", "Opus 5.6  (~5–20¢)"), ("claude-opus-5-5", "Opus 5.5  (~5–20¢)"),
            ("claude-sonnet-5-6", "Sonnet 5.6  (~3–10¢)"),
            ("claude-haiku-5-5", "Haiku 5.5  (~1¢)"));
        AgentCostLabel.Text = L.AgentCostLabel;
        Fill(AgentCostBox, settings.EffectiveAgentCostCap.ToString("0.00", CultureInfo.InvariantCulture),
            ("0.25", "$0.25"), ("0.50", "$0.50"), ("1.00", "$1.00"), ("2.00", "$2.00"));
        Option(AgentAlwaysBox, L.AgentAlwaysAllowLabel);
        AgentAlwaysBox.IsChecked = settings.AgentAlwaysAllow;
        Option(AgentQuietBox, L.AgentQuietLabel);
        AgentQuietBox.IsChecked = settings.AgentQuiet;
        Option(SessionDuckingBox, L.SessionDuckingLabel);
        SessionDuckingBox.IsChecked = settings.SessionDucking;

        _meterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        for (int i = 0; i < MeterBars; i++)
            MicMeter.Children.Add(new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 3, 0) });
        ShowMicLevel();
        _meterTimer.Tick += (_, _) =>
        {
            _micLevel = Math.Max(_meter.TakePeak(), _micLevel * 0.8); // fast attack, smooth fall
            ShowMicLevel();
        };
        _meterTimer.Start();

        _loaded = true;
        RefreshVoiceNames();

        Closed += (_, _) =>
        {
            _meterTimer.Stop();
            _meter.Dispose();
            _keys?.CancelRecording();
        };
    }

    private static string KeyState(string key) =>
        string.IsNullOrWhiteSpace(key) ? L.NotSet
        : key.Trim().Length > 8 ? $"{L.Saved} (…{key.Trim()[^4..]})" : L.Saved;

    private static void Fill(Selector box, string selected, params (string value, string text)[] items)
    {
        foreach (var (value, text) in items)
        {
            // ComboBoxItem swallows clicks outside a ComboBox, so list boxes get plain ListBoxItems
            ListBoxItem item = box is ComboBox ? new ComboBoxItem() : new ListBoxItem();
            item.Content = text;
            item.Tag = value;
            box.Items.Add(item);
            if (value == selected) box.SelectedItem = item;
        }
        if (box.SelectedItem == null && box.Items.Count > 0) box.SelectedIndex = 0;
    }

    /// <summary>A saved model that is no longer offered stays listed, so Save doesn't replace it.</summary>
    private static void FillModel(Selector box, string selected, params (string value, string text)[] items) =>
        Fill(box, selected, items.Any(i => i.value == selected) ? items : [.. items, (selected, selected)]);

    private void TitleAndDesc(TextBlock block, (string Title, string Desc) text)
    {
        block.Inlines.Add(new Run(text.Title) { FontWeight = FontWeights.SemiBold });
        block.Inlines.Add(new LineBreak());
        block.Inlines.Add(new Run(text.Desc) { FontSize = 12, Foreground = (Brush)FindResource("TextTertiary") });
    }

    private static void Option(CheckBox box, (string Title, string Desc) text)
    {
        box.Content = text.Title;
        box.Tag = text.Desc;
    }

    private static string Selected(Selector box) => (box.SelectedItem as ListBoxItem)?.Tag as string ?? "";

    /// <summary>A brush from Themes/Dark.xaml (mac design-system colors).</summary>
    private static System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource(key);

    private static void SetStatus(TextBlock block, string text, bool error)
    {
        block.Text = text;
        block.Foreground = Res(error ? "Destructive" : "TextTertiary");
    }

    // ── Microphone preview ──────────────────────────────────────────────────

    // ── Personal dictionary ─────────────────────────────────────────────────

    private readonly List<string> _words = new();

    private void OnAddWord(object sender, RoutedEventArgs e)
    {
        AddWord(AddWordBox.Text);
        AddWordBox.Clear();
        AddWordBox.Focus();
    }

    // Enter adds the word instead of pressing Save
    private void OnAddWordKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        OnAddWord(sender, e);
    }

    private void OnAddWordTextChanged(object sender, TextChangedEventArgs e) =>
        AddWordPlaceholder.Visibility = AddWordBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void AddWord(string text)
    {
        var word = text.Trim();
        if (word.Length == 0 || _words.Contains(word, StringComparer.OrdinalIgnoreCase)) return;
        _words.Add(word);

        var remove = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Content = "",
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 9,
            Margin = new Thickness(4, 0, 0, 0),
        };
        var chip = new Border
        {
            Background = (Brush)FindResource("Surface3"),
            BorderBrush = (Brush)FindResource("BorderStrong"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(11, 3, 4, 3),
            Margin = new Thickness(0, 0, 6, 6),
            Child = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                Children = { new TextBlock { Text = word, VerticalAlignment = VerticalAlignment.Center }, remove },
            },
        };
        remove.Click += (_, _) => { _words.Remove(word); DictionaryChips.Children.Remove(chip); };
        DictionaryChips.Children.Add(chip);
    }

    private const int MeterBars = 24;
    private double _micLevel;

    private void ShowMicLevel()
    {
        int lit = (int)Math.Round(Math.Min(_micLevel, 1) * MeterBars);
        for (int i = 0; i < MeterBars; i++)
            ((Border)MicMeter.Children[i]).Background = (Brush)FindResource(i < lit ? "Success" : "Surface3");
    }

    private void OnMicChanged(object sender, SelectionChangedEventArgs e)
    {
        var deviceId = Selected(MicBox);
        int generation = ++_meterGeneration;
        _micLevel = 0;
        // Opening a device can take up to a second: keep the window responsive
        _ = Task.Run(() =>
        {
            if (generation == _meterGeneration) _meter.Start(deviceId);
        });
    }

    // ── Shortcuts ───────────────────────────────────────────────────────────

    private static ShortcutAction ActionOf(object sender) => ((FrameworkElement)sender).Name switch
    {
        var n when n.StartsWith("Dictate") => ShortcutAction.Dictate,
        var n when n.StartsWith("Write") => ShortcutAction.Write,
        var n when n.StartsWith("Prompt") => ShortcutAction.Prompt,
        _ => ShortcutAction.Ask,
    };

    private string DefaultShortcut(ShortcutAction action) => action switch
    {
        ShortcutAction.Dictate => _settings.Config.DictateHotkey,
        ShortcutAction.Write => _settings.Config.WriteHotkey,
        ShortcutAction.Prompt => _settings.Config.PromptHotkey,
        _ => _settings.Config.Hotkey,
    };

    private void SetShortcut(ShortcutAction action, string text)
    {
        var normalized = text.Equals(OffValue, StringComparison.OrdinalIgnoreCase) ? OffValue
            : HotkeyParser.TryParse(text, out var chord) ? HotkeyParser.Format(chord)
            : HotkeyParser.ParseOrDefault(DefaultShortcut(action)).text;
        _shortcuts[action] = normalized;
        ShowKeys(_shortcutBoxes[action], normalized == OffValue ? L.Off : normalized);
    }

    private void OnShortcutChange(object sender, RoutedEventArgs e)
    {
        var action = ActionOf(sender);
        if (_keys == null) return;

        var box = _shortcutBoxes[action];
        ShowKeys(box, L.HotkeyPress);
        box.Background = new SolidColorBrush(Color.FromArgb(0x33, 0x25, 0x63, 0xEB)); // accent tint while recording
        SetStatus(ShortcutStatus, "", error: false);

        _keys.BeginRecording(text => Dispatcher.InvokeAsync(() =>
        {
            box.ClearValue(Border.BackgroundProperty);
            if (text == null)
            {
                SetShortcut(action, _shortcuts[action]); // Esc: keep the old one
                return;
            }
            if (!HotkeyParser.TryParse(text, out _))
            {
                SetShortcut(action, _shortcuts[action]);
                SetStatus(ShortcutStatus, L.HotkeyInvalid, error: true);
                return;
            }
            SetShortcut(action, text);
        }));
    }

    private void OnShortcutResetAll(object sender, RoutedEventArgs e)
    {
        foreach (var action in _shortcutBoxes.Keys) SetShortcut(action, DefaultShortcut(action));
        SetStatus(ShortcutStatus, "", error: false);
    }

    // "Ctrl+Win" → one key cap per key; anything else (Off, "Press the combination…") as plain text
    private void ShowKeys(Border box, string text)
    {
        var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        if (HotkeyParser.TryParse(text, out _))
            foreach (var key in text.Split('+'))
                row.Children.Add(new Border
                {
                    Background = (Brush)FindResource("Surface3"),
                    BorderBrush = (Brush)FindResource("BorderStrong"),
                    BorderThickness = new Thickness(1, 1, 1, 2),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(7, 1, 7, 2),
                    Margin = new Thickness(4, 0, 0, 0),
                    MinWidth = 26,
                    Child = new TextBlock { Text = key, FontSize = 12, FontWeight = FontWeights.Medium, TextAlignment = TextAlignment.Center },
                });
        else
            row.Children.Add(new TextBlock { Text = text, Foreground = (Brush)FindResource("TextTertiary"), VerticalAlignment = VerticalAlignment.Center });
        box.Child = row;
    }

    private void OnShortcutOff(object sender, RoutedEventArgs e) => SetShortcut(ActionOf(sender), OffValue);

    // ── Voices ──────────────────────────────────────────────────────────────

    private void OnVoiceEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded) RefreshVoiceNames();
    }

    private double VoiceSpeed => double.Parse(Selected(VoiceSpeedBox), CultureInfo.InvariantCulture);

    private string ElevenKeyInUse =>
        string.IsNullOrWhiteSpace(ElevenKey.Password) ? _settings.ElevenLabsApiKey : ElevenKey.Password.Trim();

    /// <summary>Lists ElevenLabs voices when ElevenLabs will speak, else the installed Windows voices.</summary>
    private async void RefreshVoiceNames()
    {
        int generation = ++_voiceGeneration;
        var engine = Selected(VoiceBox);
        var key = ElevenKeyInUse;
        bool useElevenLabs = engine == "ElevenLabs" || (engine == "Auto" && !string.IsNullOrWhiteSpace(key));

        VoiceNameBox.Items.Clear();
        SetStatus(VoiceNameStatus, "", error: false);
        _voiceListIsElevenLabs = useElevenLabs;

        if (!useElevenLabs || string.IsNullOrWhiteSpace(key))
        {
            var installed = WindowsVoiceService.InstalledVoices();
            Fill(VoiceNameBox, _settings.WindowsVoice,
                [("", L.VoiceByLanguage), .. installed.Select(v => (v.name, $"{v.name}  ({v.culture})"))]);
            _voiceListIsElevenLabs = false;
            return;
        }

        VoiceNameStatus.Text = L.LoadingVoices;
        try
        {
            var voices = await ElevenLabsService.ListVoicesAsync(key, _settings.Config.Endpoints.ElevenLabs);
            if (generation != _voiceGeneration) return;
            Fill(VoiceNameBox, _settings.EffectiveElevenLabsVoiceId, [.. voices]);
            VoiceNameStatus.Text = L.ElevenFreeNote;
        }
        catch (Exception ex)
        {
            if (generation != _voiceGeneration) return;
            SetStatus(VoiceNameStatus, L.VoicesFailed(ex.Message), error: true);
        }
    }

    private async void OnTestSound(object sender, RoutedEventArgs e)
    {
        TestSoundButton.IsEnabled = false;
        var device = Selected(SpeakerBox);
        try { await Task.Run(() => AudioOutput.PlayTestSoundAsync(device)); }
        catch (Exception ex) { SetStatus(VoiceNameStatus, L.TestFail(ex.Message), error: true); }
        finally { TestSoundButton.IsEnabled = true; }
    }

    private async void OnPreview(object sender, RoutedEventArgs e)
    {
        var voice = Selected(VoiceNameBox);
        double speed = VoiceSpeed;
        PreviewButton.IsEnabled = false;
        try
        {
            if (_voiceListIsElevenLabs)
            {
                using var eleven = new ElevenLabsService(_settings);
                await eleven.SpeakWithAsync(L.PreviewText, ElevenKeyInUse, voice, speed, Selected(SpeakerBox), null);
            }
            else
            {
                using var windows = new WindowsVoiceService(() => voice, () => speed);
                await Task.Run(() => windows.SpeakAsync(L.PreviewText, null, CancellationToken.None));
            }
            VoiceNameStatus.Foreground = Res("TextTertiary");
        }
        catch (Exception ex)
        {
            SetStatus(VoiceNameStatus, L.TestFail(ex.Message), error: true);
        }
        finally
        {
            PreviewButton.IsEnabled = true;
        }
    }

    private async void OnAccuracyReport(object sender, RoutedEventArgs e)
    {
        var key = string.IsNullOrWhiteSpace(AssemblyKey.Password) ? _settings.AssemblyAiApiKey : AssemblyKey.Password.Trim();
        if (!Directory.Exists(AccuracyReport.Folder) || Directory.GetFiles(AccuracyReport.Folder, "*.wav").Length == 0)
        {
            ReportStatus.Text = L.ReportNone;
            return;
        }
        ReportButton.IsEnabled = false;
        try
        {
            var path = await AccuracyReport.RunAsync(key, new Progress<string>(s => ReportStatus.Text = L.ReportProgress(s)), CancellationToken.None);
            ReportStatus.Text = "";
            AccuracyReport.Open(path);
        }
        catch (Exception ex)
        {
            Logger.Log($"[Recordings] Report failed: {ex.Message}");
            ReportStatus.Text = L.ReportFailed(ex.Message);
        }
        finally
        {
            ReportButton.IsEnabled = true;
        }
    }

    // ── Key tests ───────────────────────────────────────────────────────────

    private async void OnTestClaude(object sender, RoutedEventArgs e) =>
        await RunTest(ClaudeKey, _settings.AnthropicApiKey, ClaudeStatus, ClaudeTest,
            key => ClaudeService.TestKeyAsync(key, _settings.Config.Endpoints.Anthropic, Selected(ModelBox)));

    private async void OnTestAssembly(object sender, RoutedEventArgs e) =>
        await RunTest(AssemblyKey, _settings.AssemblyAiApiKey, AssemblyStatus, AssemblyTest,
            AssemblyAIService.TestKeyAsync);

    private async void OnTestEleven(object sender, RoutedEventArgs e)
    {
        await RunTest(ElevenKey, _settings.ElevenLabsApiKey, ElevenStatus, ElevenTest,
            key => ElevenLabsService.TestKeyAsync(key, _settings.Config.Endpoints.ElevenLabs));
        RefreshVoiceNames();
    }

    private static async Task RunTest(PasswordBox box, string savedKey, TextBlock status, Button button,
        Func<string, Task<(bool ok, string message)>> test)
    {
        var key = string.IsNullOrWhiteSpace(box.Password) ? savedKey : box.Password;
        if (string.IsNullOrWhiteSpace(key))
        {
            status.Text = L.NotSet;
            return;
        }

        button.IsEnabled = false;
        status.Text = L.Testing;
        try
        {
            var (ok, message) = await test(key);
            status.Text = ok ? $"{L.TestOk} — {message}" : L.TestFail(message);
            status.Foreground = Res(ok ? "Success" : "Destructive");
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    // ── Save / cancel ───────────────────────────────────────────────────────

    private void OnSave(object sender, RoutedEventArgs e)
    {
        // Two actions on the same combination would fight over it
        var duplicate = _shortcuts.Values.Where(v => v != OffValue).GroupBy(v => v).FirstOrDefault(g => g.Count() > 1);
        if (duplicate != null)
        {
            Tabs.SelectedItem = ShortcutsTab;
            SetStatus(ShortcutStatus, L.HotkeyDuplicate(duplicate.Key), error: true);
            return;
        }

        if (!string.IsNullOrWhiteSpace(ClaudeKey.Password)) _settings.AnthropicApiKey = ClaudeKey.Password.Trim();
        if (!string.IsNullOrWhiteSpace(AssemblyKey.Password)) _settings.AssemblyAiApiKey = AssemblyKey.Password.Trim();
        if (!string.IsNullOrWhiteSpace(ElevenKey.Password)) _settings.ElevenLabsApiKey = ElevenKey.Password.Trim();

        _settings.Voice = Selected(VoiceBox);
        if (VoiceNameBox.SelectedItem != null)
        {
            if (_voiceListIsElevenLabs) _settings.ElevenLabsVoiceId = Selected(VoiceNameBox);
            else _settings.WindowsVoice = Selected(VoiceNameBox);
        }
        _settings.VoiceSpeed = VoiceSpeed;
        _settings.MicDeviceId = Selected(MicBox);

        // Stored empty when equal to the shipped default, so a new default reaches the user
        _settings.Hotkey = StoredShortcut(ShortcutAction.Ask);
        _settings.DictateHotkey = StoredShortcut(ShortcutAction.Dictate);
        _settings.WriteHotkey = StoredShortcut(ShortcutAction.Write);
        _settings.PromptHotkey = StoredShortcut(ShortcutAction.Prompt);

        _settings.DictationCleanup = CleanupBox.IsChecked == true;
        _settings.LearnWords = LearnBox.IsChecked == true;
        _settings.KeepRecordings = RecordBox.IsChecked == true;
        _settings.Dictionary = [.. _words];

        _settings.PrimaryModel = Selected(ModelBox);
        _settings.EscalationModel = Selected(EscalationBox);
        _settings.Language = Selected(LanguageBox);
        _settings.AlwaysShowCursor = Selected(CursorShowBox) == "always";
        _settings.HideCursor = Selected(CursorShowBox) == "pointing";
        _settings.CursorColor = Selected(CursorColorBox);
        _settings.ScreenHighlight = HighlightBox.IsChecked == true;
        _settings.ShowNotch = ShowNotchBox.IsChecked == true;
        _settings.SpeakerDeviceId = Selected(SpeakerBox);
        _settings.Captions = CaptionsBox.IsChecked == true;
        _settings.ShowInRecordings = RecordingsBox.IsChecked == true;
        _settings.CopyAnswers = CopyAnswersBox.IsChecked == true;
        _settings.TutorMode = TutorBox.IsChecked == true;
        _settings.AgentModel = Selected(AgentModelBox);
        _settings.AgentCostCap = double.TryParse(Selected(AgentCostBox), NumberStyles.Float, CultureInfo.InvariantCulture, out var cap) ? cap : 0;
        _settings.AgentAlwaysAllow = AgentAlwaysBox.IsChecked == true;
        _settings.AgentQuiet = AgentQuietBox.IsChecked == true;
        _settings.SessionDucking = SessionDuckingBox.IsChecked == true;

        try
        {
            _settings.Save();
            if (AutostartBox.IsChecked == true != Autostart.IsEnabled)
                Autostart.Set(AutostartBox.IsChecked == true);
        }
        catch (Exception ex)
        {
            Logger.Error($"[Settings] Save failed: {ex.Message}");
            System.Windows.MessageBox.Show(this, L.SaveFailed(ex.Message), Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        L.Setting = _settings.Language;
        Saved?.Invoke(); // the window stays open: Save applies, Close/Cancel leaves
        SaveButton.Content = L.SaveDone;
        _ = Task.Delay(1500).ContinueWith(_ => Dispatcher.InvokeAsync(() => SaveButton.Content = L.Save));
    }

    /// <summary>Settings were saved; apply them now (the window stays open).</summary>
    public event Action? Saved;

    private string StoredShortcut(ShortcutAction action)
    {
        var value = _shortcuts[action];
        return value == HotkeyParser.ParseOrDefault(DefaultShortcut(action)).text ? "" : value;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
