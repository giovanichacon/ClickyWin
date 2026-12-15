using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using ClickyWindows.Helpers;
using ClickyWindows.Models;
using ClickyWindows.Services;
using ClickyWindows.Settings;

namespace ClickyWindows;

/// <summary>
/// Application entry point. Owns the tray icon and quick panel, the keyboard hook, and routes
/// shortcuts: Ask → <see cref="CompanionManager"/>, Dictate/Write → <see cref="DictationManager"/>
/// (one at a time, they share the microphone).
/// </summary>
public partial class App
{
    private NotifyIcon? _trayIcon;
    private QuickPanel? _panel;
    private NotchWindow? _notch;
    private AudioCaptureService? _mic;
    private CompanionManager? _companion;
    private DictationManager? _dictation;
    private KeyboardHookService? _keys;
    private OverlayWindow? _overlay;
    private HighlightWindow? _highlight;
    private SketchWindow? _sketch;
    private AgentController? _agent;
    private TaskSession? _session;
    private MainWindow? _mainWindow;
    private AppSettings _settings = new();
    private SetupWindow? _setupWindow;
    private string _askText = HotkeyParser.Default, _dictateText = "", _writeText = "", _promptText = "";
    private string _lastQuestion = "", _lastAnswer = "", _lastModel = "";
    private ShortcutAction _typingMode;

    // Which shortcut owns the current gesture. Touched only on the hook's event task (one at a time).
    private ShortcutAction? _gestureOwner;

    // Held in a field for the whole process lifetime: a local would be collected by the GC,
    // releasing the mutex and letting a second instance start.
    private static System.Threading.Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Single-instance guard — before touching Logger, so a second launch can't rotate
        // the running instance's log file.
        _singleInstanceMutex = new System.Threading.Mutex(true,
            "ClickyWindows_SingleInstance" + (AppSettings.TestFolder != null ? "_Test" : ""), out bool isFirst);
        if (!isFirst)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            System.Windows.MessageBox.Show(
                L.AlreadyRunning,
                "Clicky", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        InstallCrashHandlers();

        // Wire Logger to tray balloon tips (async: callers may be on background threads)
        Logger.OnError += msg => Dispatcher.InvokeAsync(() => ShowBalloon(msg, ToolTipIcon.Error));
        Logger.OnInfo  += msg => Dispatcher.InvokeAsync(() => ShowBalloon(msg, ToolTipIcon.Info));

        Logger.Log("=== Clicky starting ===");
        _ = Task.Run(AudioDucker.Restore); // a crash mid hands-free session left other apps turned down

        _settings = AppSettings.Load();
        Win32.SetCapturable(_settings.ShowInRecordings);
        L.Setting = _settings.Language;
        Logger.Log($"Settings: {AppSettings.FilePath} | config: {AppConfig.FilePath}");
        Logger.Log($"Models: {_settings.EffectivePrimaryModel} → {_settings.EffectiveEscalationModel ?? "no escalation"}");

        _mic = new AudioCaptureService { DeviceId = _settings.MicDeviceId };
        if (_settings.Config.MicWarmUp)
            _ = Task.Run(_mic.WarmUpAsync); // first press starts fast (mic indicator blinks once)

        _companion = new CompanionManager(_settings, _mic);
        _dictation = new DictationManager(_settings, _mic, Dispatcher);

        _overlay = new OverlayWindow();
        _highlight = new HighlightWindow();
        _sketch = new SketchWindow();
        _companion.Teacher.MarksChanged += (marks, slowness) => Dispatcher.InvokeAsync(() => _sketch.Draw(marks, slowness));
        _companion.Teacher.MarksCleared += () => Dispatcher.InvokeAsync(_sketch.Clear);
        _overlay.Show();

        _mainWindow = new MainWindow(_companion, _dictation, _overlay);
        MainWindow = _mainWindow;
        _mainWindow.Show();

        _keys = new KeyboardHookService();
        string? RepeatBlocker() => _paused ? L.Paused :
            !_settings.HasRequiredKeys ? L.NeedKeys :
            _dictation.IsBusy || _companion.State != AppState.Idle || _session?.IsActive == true || _agent?.IsRunning == true
                ? L.RepeatUnavailable : null;
        _panel = new QuickPanel(_settings, OpenSetup, QuitApp, RepeatBlocker, question =>
        {
            _panel?.Hide();
            _companion.AskText(question);
        });
        _companion.StateChanged += state => Dispatcher.InvokeAsync(() => _panel.SetState(state));
        _dictation.StateChanged += state => Dispatcher.InvokeAsync(() => _panel.SetState(state));
        _companion.AnswerReady += OnAnswerReady;

        _notch = new NotchWindow(ToggleNotchPanel, OpenSetup, _keys);
        ApplyCursor();
        _companion.StateChanged += state => Dispatcher.InvokeAsync(() => _notch.SetState(state, ShortcutAction.Ask));
        _companion.Caption += text => Dispatcher.InvokeAsync(() => { if (_settings.Captions) _overlay.ShowCaption(text); });
        _companion.StateChanged += state => Dispatcher.InvokeAsync(() => { if (state != AppState.Speaking) _overlay.HideCaption(); });
        _companion.StateChanged += state => Dispatcher.InvokeAsync(() =>
            _highlight?.SetActive(_settings.ScreenHighlight && state is AppState.Listening or AppState.Processing));
        _dictation.StateChanged += state => Dispatcher.InvokeAsync(() => _notch.SetState(state, _typingMode));
        if (_settings.ShowNotch) _notch.Show();

        // Computer use: "do this for me" → Allow card → countdown → Clicky clicks and types
        var agentCard = new AgentCard();
        _agent = new AgentController(_settings, _companion, agentCard);
        _session = new TaskSession(_settings, _mic, _companion, _agent, agentCard);
        _agentCardAsking = () => agentCard.IsAsking;
        _companion.DoRequested += (task, request) => Dispatcher.InvokeAsync(() =>
            _ = _agent.RunAsync(task, request, preApproved: _session.IsActive));
        _agent.Finished += (question, answer) => OnAnswerReady(question, answer, "");
        _session.EndedByItself += () =>
        {
            _keys?.ReleaseHandsFree(ShortcutAction.Ask); // the double-tap gesture is still "locked" in the hook
            if (_gestureOwner == ShortcutAction.Ask) _gestureOwner = null;
        };
        _dictation.Inserted += _ => Dispatcher.InvokeAsync(() => _panel.SetDictations(_dictation.Recent));

        _keys.Started += OnShortcutStarted;
        _keys.Finished += OnShortcutFinished;
        _keys.Cancelled += OnShortcutCancelled;
        _keys.HandsFreeLocked += action =>
        {
            if (_gestureOwner != action) return;
            if (action != ShortcutAction.Ask)
            {
                Dispatcher.InvokeAsync(_overlay.ShowHandsFree);
                _dictation.NotifyHandsFree();
                return;
            }
            // Double-tap Ask: hands-free task session instead of a question
            _companion.OnPushToTalkCancelled();
            _session?.Start();
        };
        ApplyShortcuts();
        _keys.Start();

        SetupTrayIcon();

        Logger.Log($"Clicky ready. Ask: {_askText} | Dictate: {_dictateText} | Write: {_writeText} | Prompt: {_promptText}");
        int claudeArg = Array.IndexOf(e.Args, "--claude"), cwdArg = Array.IndexOf(e.Args, "--cwd");
        if (claudeArg >= 0 && claudeArg + 1 < e.Args.Length) // testing: an Engineer task without the hotkey (Claude Code CLI)
            _ = _agent.RunEngineerAsync(e.Args[claudeArg + 1], e.Args[claudeArg + 1], preApproved: true,
                cwdArg >= 0 && cwdArg + 1 < e.Args.Length ? e.Args[cwdArg + 1] : null);
        int doArg = Array.IndexOf(e.Args, "--do"), askArg = Array.IndexOf(e.Args, "--ask"), sayArg = Array.IndexOf(e.Args, "--session-say");
        if (sayArg >= 0 && sayArg + 1 < e.Args.Length && _settings.HasRequiredKeys)
            _ = SessionTestAsync(e.Args[sayArg + 1].Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        if (askArg >= 0 && askArg + 1 < e.Args.Length && _settings.HasRequiredKeys)
            _companion.AskText(e.Args[askArg + 1]); // testing: a spoken question without the mic
        if (doArg >= 0 && doArg + 1 < e.Args.Length && _settings.HasRequiredKeys)
            _ = _agent.RunAsync(ClaudeService.ParseDoTask($"[DO:{e.Args[doArg + 1]}]") ?? new DoTask("worker", e.Args[doArg + 1]),
                e.Args[doArg + 1]); // testing: a task without the hotkey ("runner: youtube …" picks the rank)
        else if (e.Args.Contains("--panel"))
            _panel.ShowNearTray();
        else if (_settings.HasRequiredKeys && !e.Args.Contains("--settings"))
            ShowBalloon(L.Ready(_askText), ToolTipIcon.Info);
        else
            OpenSetup(); // first run (keys are needed before anything works) or "--settings"
    }

    // ── Shortcut routing (hook event task) ──────────────────────────────────

    private void ApplyShortcuts()
    {
        var bindings = new List<KeyboardHookService.Binding>();
        _askText = Bind(ShortcutAction.Ask, _settings.EffectiveHotkey, _settings.Config.Hotkey, true, bindings); // double-tap = task session
        _dictateText = Bind(ShortcutAction.Dictate, _settings.EffectiveDictateHotkey, _settings.Config.DictateHotkey, true, bindings);
        _writeText = Bind(ShortcutAction.Write, _settings.EffectiveWriteHotkey, _settings.Config.WriteHotkey, true, bindings);
        _promptText = Bind(ShortcutAction.Prompt, _settings.EffectivePromptHotkey, _settings.Config.PromptHotkey, true, bindings);
        _keys?.SetBindings(_paused ? [] : bindings);
        _notch?.Configure(_paused, _settings.HasRequiredKeys, _settings.EffectivePrimaryModel,
            _askText, _dictateText, _writeText, _promptText);
        _panel?.SetShortcuts(_askText, _dictateText, _writeText, _promptText);
    }

    private static string Bind(ShortcutAction action, string text, string fallback, bool handsFree,
        List<KeyboardHookService.Binding> into)
    {
        if (text.Equals("Off", StringComparison.OrdinalIgnoreCase)) return L.Off;
        var (chord, shown) = HotkeyParser.ParseOrDefault(text, HotkeyParser.TryParse(fallback, out _) ? fallback : HotkeyParser.Default);
        into.Add(new KeyboardHookService.Binding(action, chord, handsFree));
        return shown;
    }

    /// <summary>Tray "Pause Clicky": every shortcut is off until resumed (not saved; a restart resumes).</summary>
    private bool _paused;

    private void TogglePause()
    {
        _paused = !_paused;
        Logger.Log(_paused ? "Paused" : "Resumed");
        ApplyShortcuts();
        RebuildTrayMenu();
    }

    private void OnShortcutStarted(ShortcutAction action)
    {
        if (_companion == null || _dictation == null) return;
        if (action == ShortcutAction.Ask)
        {
            if (_dictation.IsBusy) return;
            _gestureOwner = action;
            _companion.OnPushToTalkPressed();
        }
        else
        {
            if (_companion.IsListening || _dictation.IsBusy) return;
            _gestureOwner = action;
            _companion.StopSpeaking();
            _typingMode = action;
            Dispatcher.InvokeAsync(() => _overlay?.SetMode(action));
            _dictation.Start(action switch
            {
                ShortcutAction.Write => DictationMode.Write,
                ShortcutAction.Prompt => DictationMode.Prompt,
                _ => DictationMode.Dictate,
            });
        }
    }

    private void OnShortcutFinished(ShortcutAction action)
    {
        if (_gestureOwner != action) return;
        _gestureOwner = null;
        if (action == ShortcutAction.Ask && _session?.IsActive == true)
        {
            _session.End("shortcut"); // tapped again
            return;
        }
        if (action == ShortcutAction.Ask) _companion?.OnPushToTalkReleased();
        else _dictation?.Finish();
    }

    private void OnShortcutCancelled(ShortcutAction action)
    {
        if (_gestureOwner != action) return;
        _gestureOwner = null;
        if (action == ShortcutAction.Ask && _session?.IsActive == true)
        {
            _session.End("Esc");
            return;
        }
        if (action == ShortcutAction.Ask) _companion?.OnPushToTalkCancelled();
        else _dictation?.Cancel();
    }

    /// <summary>
    /// Testing: a task session without the mic; each "|"-separated line is "heard" once Clicky is
    /// free (or is waiting for an answer); a line starting with "!" is said 9 s later even mid-task.
    /// Then the session ends.
    /// </summary>
    private async Task SessionTestAsync(string[] lines)
    {
        _session!.Start(withMic: false);
        foreach (var raw in lines)
        {
            var line = raw.TrimStart('!');
            if (raw.StartsWith('!')) // said mid-task ("!stop"), without waiting for Clicky to be free
            {
                await Task.Delay(9000);
                Logger.Log($"[Session] (test) says: \"{line}\"");
                _session.Hear(line);
                continue;
            }
            await Task.Delay(2000);
            while (!((_agent!.IsRunning == false && _companion!.State == AppState.Idle) || _agentCardAsking()))
                await Task.Delay(300);
            await Task.Delay(500);
            Logger.Log($"[Session] (test) says: \"{line}\"");
            _session.Hear(line);
        }
        await Task.Delay(2000);
        while (_agent!.IsRunning || _companion!.State != AppState.Idle) await Task.Delay(300);
        _session.End("test done");
    }

    private Func<bool> _agentCardAsking = () => false;

    private void OnAnswerReady(string question, string answer, string model)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _lastQuestion = question;
            _lastAnswer = answer;
            _lastModel = model;
            _panel?.SetAnswer(question, answer, model);
            if (_settings.CopyAnswers) TextInserter.SetClipboardText(answer);
        });
    }

    // ── Settings ────────────────────────────────────────────────────────────

    private void OpenSetup()
    {
        if (_setupWindow != null)
        {
            BringToFront(_setupWindow);
            return;
        }

        _setupWindow = new SetupWindow(_settings, _keys);
        // Opened from the non-activating notch, Windows keeps it behind the foreground app
        _setupWindow.ContentRendered += (s, _) => BringToFront((Window)s!);
        _setupWindow.Saved += () =>
            {
                if (_mic != null) _mic.DeviceId = _settings.MicDeviceId;
                ApplyCursor();
                if (_settings.ShowNotch) _notch?.Show(); else _notch?.Hide();
                Win32.SetCapturable(_settings.ShowInRecordings);
                if (!_settings.TutorMode) _companion?.StopTutor();
                ApplyShortcuts();
                _panel?.Localize();
                _panel?.SetAnswer(_lastQuestion, _lastAnswer, _lastModel);
                RebuildTrayMenu();
                Logger.Log($"Models: {_settings.EffectivePrimaryModel} → {_settings.EffectiveEscalationModel ?? "no escalation"}");
                if (_settings.HasRequiredKeys)
                    ShowBalloon(L.Ready(_askText), ToolTipIcon.Info);
            };
        try
        {
            _setupWindow.ShowDialog();
        }
        finally
        {
            _setupWindow = null;
        }
    }

    // Topmost on/off lifts the window even when Windows' foreground lock refuses Activate()
    private static void BringToFront(Window w)
    {
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Topmost = true;
        w.Topmost = false;
        w.Activate();
    }

    private void ApplyCursor()
    {
        System.Windows.Media.Color color;
        try { color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_settings.CursorColor); }
        catch (FormatException) { color = System.Windows.Media.Color.FromRgb(0x33, 0x80, 0xFF); }
        _overlay?.SetCursor(_settings.AlwaysShowCursor, _settings.HideCursor, color);
        _highlight?.SetColor(color);
        _sketch?.SetColor(color);
        _notch?.SetIconColor(color);
        if (!_settings.ScreenHighlight) _highlight?.SetActive(false);
    }

    // ── Tray ────────────────────────────────────────────────────────────────

    private void SetupTrayIcon()
    {
        var icon = MakeTrayIcon(SystemInformation.SmallIconSize.Width);

        _trayIcon = new NotifyIcon { Icon = icon, Visible = true };
        _trayIcon.MouseUp += (_, args) =>
        {
            if (args.Button != MouseButtons.Left || _panel == null) return;
            if (_panel.IsVisible) _panel.Hide();
            else
            {
                _panel.SetDictations(_dictation?.Recent ?? []);
                _panel.ShowNearTray();
            }
        };
        RebuildTrayMenu();
    }

    private void ToggleNotchPanel(string section)
    {
        if (_panel == null || _notch == null) return;
        if (_panel.IsVisible && section == "") _panel.Hide();
        else if (section != "" || (DateTime.UtcNow - _panel.HiddenAt).TotalMilliseconds > 400)
        {
            _panel.SetDictations(_dictation?.Recent ?? []);
            _panel.ShowBelow(_notch.Anchor, section);
        }
    }

    /// <summary>
    /// The mac menu-bar icon: the Clicky triangle (70 % of the icon, tilted like the cursor),
    /// in the cursor blue so it reads on light and dark taskbars. Drawn at the tray's DPI size.
    /// </summary>
    private static Icon MakeTrayIcon(int size)
    {
        using var bitmap = new Bitmap(size, size);
        using (var g = System.Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(System.Drawing.Color.Transparent);
            double side = size * 0.7, c = size / 2.0, h = side * Math.Sqrt(3) / 2;
            (double X, double Y)[] corners = [(c, c - h / 1.5), (c - side / 2, c + h / 3), (c + side / 2, c + h / 3)];
            double a = -35 * Math.PI / 180; // screen y points down, so -35° tilts the tip up-left as on mac
            var points = corners.Select(p => new PointF(
                (float)(c + Math.Cos(a) * (p.X - c) - Math.Sin(a) * (p.Y - c)),
                (float)(c + Math.Sin(a) * (p.X - c) + Math.Cos(a) * (p.Y - c)))).ToArray();
            using var fill = new SolidBrush(System.Drawing.Color.FromArgb(0x33, 0x80, 0xFF));
            g.FillPolygon(fill, points);
        }
        return System.Drawing.Icon.FromHandle(bitmap.GetHicon());
    }

    /// <summary>Menu text follows the UI language, so it is rebuilt after Settings are saved.</summary>
    private void RebuildTrayMenu()
    {
        if (_trayIcon == null) return;
        var old = _trayIcon.ContextMenuStrip;

        var menu = new ContextMenuStrip();
        menu.Items.Add($"Clicky  |  {L.HoldToTalk(_askText)}").Enabled = false;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(L.MenuPause, null, (_, _) => TogglePause()) { Checked = _paused });
        menu.Items.Add(L.MenuSettings, null, (_, _) => OpenSetup());
        menu.Items.Add(L.MenuLog, null, (_, _) => OpenLog());
        menu.Items.Add(L.MenuFolder, null, (_, _) => OpenSettingsFolder());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.MenuQuit, null, (_, _) => QuitApp());

        DarkMenu.Apply(menu);
        _trayIcon.ContextMenuStrip = menu;
        var tip = _paused ? $"Clicky — {L.Paused}" : $"Clicky — {L.HoldToTalk(_askText)}";
        _trayIcon.Text = tip.Length > 63 ? tip[..63] : tip; // NotifyIcon limit
        old?.Dispose();
    }

    private void ShowBalloon(string message, ToolTipIcon icon)
    {
        _trayIcon?.ShowBalloonTip(5000, "Clicky", message, icon);
    }

    private void OpenLog()
    {
        try { System.Diagnostics.Process.Start("notepad.exe", Logger.LogFilePath); }
        catch { }
    }

    private void OpenSettingsFolder()
    {
        var dir = Path.GetDirectoryName(Logger.LogFilePath)!;
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start("explorer.exe", dir);
    }

    private async void QuitApp()
    {
        try
        {
            _session?.End("quit");
            _agent?.Stop();
            _trayIcon?.Dispose();
            _keys?.Dispose();
            var cleanup = Task.WhenAll(
                _companion?.DisposeAsync().AsTask() ?? Task.CompletedTask,
                _dictation?.DisposeAsync().AsTask() ?? Task.CompletedTask);
            await cleanup.WaitAsync(TimeSpan.FromSeconds(2));
            _mic?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Log($"[Quit] Cleanup error: {ex.Message}");
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIcon?.Dispose();
        _keys?.Dispose();
        Logger.Log("=== Clicky exiting ===");
        Logger.Flush(TimeSpan.FromSeconds(1));
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    // ── Crash handling ──────────────────────────────────────────────────────
    // A tray app has no window to show a crash dialog, so unhandled errors are logged and,
    // where possible, survived: one failed interaction must not kill the background app.

    private void InstallCrashHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Logger.Error($"[Crash] UI thread: {args.Exception}");
            args.Handled = true;
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Logger.Log($"[Crash] Unobserved task exception: {args.Exception}");
            args.SetObserved();
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            // Background-thread exception: the runtime terminates the process after this
            Logger.Log($"[Crash] Fatal (terminating={args.IsTerminating}): {args.ExceptionObject}");
            AudioDucker.Restore();
            Logger.Flush(TimeSpan.FromSeconds(1));
        };
    }
}
