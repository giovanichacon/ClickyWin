using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ClickyWindows.Services;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ClickyWindows.Helpers;
using ClickyWindows.Models;

namespace ClickyWindows;

// Keep focus in the destination app while a mode is held.
public partial class NotchWindow : Window
{
    private readonly Action<string> _togglePanel;
    private readonly Action _openSettings;
    private bool _idle = true;
    // Hover is polled: mouse enter/leave was unreliable on this non-activating window and as it resized
    private readonly System.Windows.Threading.DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private bool _hover;
    private int _misses;

    private AppState _state;
    private ShortcutAction _mode;
    private bool _paused;
    private bool _ready;
    private readonly KeyboardHookService _keys;

    public NotchWindow(Action<string> togglePanel, Action openSettings, KeyboardHookService keys)
    {
        InitializeComponent();
        _keys = keys;
        MaxWidth = SystemParameters.WorkArea.Width;
        _togglePanel = togglePanel;
        _openSettings = openSettings;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            const int WS_EX_TOOLWINDOW = 0x80; // no Alt+Tab entry
            Win32.SetWindowLong(hwnd, Win32.GWL_EXSTYLE,
                Win32.GetWindowLong(hwnd, Win32.GWL_EXSTYLE) | Win32.WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            Win32.SetWindowDisplayAffinity(hwnd, Win32.WDA_EXCLUDEFROMCAPTURE);
        };
        SizeChanged += (_, _) => Place();
        _hoverTimer.Tick += (_, _) => PollHover();
        IsVisibleChanged += (_, _) => { if (IsVisible) _hoverTimer.Start(); else _hoverTimer.Stop(); };
        Apply();
    }

    /// <summary>Bottom center of the pill in screen DIPs, where the panel hangs from.</summary>
    public System.Windows.Point Anchor => new(Left + ActualWidth / 2, Top + ActualHeight);

    private void Place()
    {
        Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
        Top = 0;
    }

    public void Configure(bool paused, bool ready, string model, params string[] shortcuts)
    {
        _paused = paused;
        _ready = ready;
        Model.Text = "  ·  " + SetupWindow.DisplayModelName(model);
        Modes.Children.Clear();
        foreach (var action in Enum.GetValues<ShortcutAction>())
        {
            var label = new System.Windows.Controls.TextBlock();
            label.Inlines.Add(L.Mode(action));
            label.Inlines.Add(new System.Windows.Documents.Run("  " + shortcuts[(int)action]) { FontSize = 13 });
            var button = new Button
            {
                Tag = action, Content = label, Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(2, 0, 2, 0), IsEnabled = !paused && ready,
                ToolTip = paused ? L.Paused : !ready ? L.NeedKeys : L.HoldMode
            };
            System.Windows.Controls.ToolTipService.SetShowOnDisabled(button, true);
            System.Windows.Automation.AutomationProperties.SetName(button, label.Text + " · " + L.HoldMode);
            button.PreviewMouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (button.CaptureMouse()) _keys.StartPointer(action);
            };
            button.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (!button.IsMouseCaptured) return;
                e.Handled = true;
                _keys.EndPointer(false);
                button.ReleaseMouseCapture();
            };
            button.LostMouseCapture += (_, _) => _keys.EndPointer(true);
            Modes.Children.Add(button);
        }
        SetState(_state, _mode);
    }

    public void SetState(AppState state, ShortcutAction mode)
    {
        _state = state;
        _mode = mode;
        _idle = state == AppState.Idle;
        HistoryButton.Content = L.History;
        SettingsButton.Content = L.MenuSettings.TrimEnd('…');
        MoreButton.Content = L.More;
        StatusText.Text = state switch
        {
            AppState.Listening => L.PanelListening,
            AppState.Processing => L.Processing(mode),
            AppState.Speaking => L.PanelSpeaking,
            _ => _paused ? L.Paused : !_ready ? L.MenuSettings : L.PanelReady
        };
        StatusDot.Fill = (System.Windows.Media.Brush)FindResource(!_idle ? "AccentText" : _paused || !_ready ? "Warning" : "Success");
        foreach (Button button in Modes.Children)
            button.Style = (Style)FindResource(!_idle && (ShortcutAction)button.Tag == mode ? "SpeechPrimary" : "SpeechButton");
        Apply();
    }

    /// <summary>Same color as the cursor (Settings > Cursor).</summary>
    public void SetIconColor(Color color) => IdleIcon.Fill = new SolidColorBrush(color);

    private void PollHover()
    {
        if (!Win32.GetCursorPos(out var p) || ActualWidth == 0) return;
        var tl = PointToScreen(new System.Windows.Point(0, 0));
        var br = PointToScreen(new System.Windows.Point(ActualWidth, ActualHeight));
        bool inside = p.X >= tl.X - 8 && p.X <= br.X + 8 && p.Y <= br.Y + 4;
        // Closing waits ~360 ms so a pass over the edge doesn't make it flicker
        _misses = inside ? 0 : _misses + 1;
        bool hover = inside || (_hover && _misses < 3);
        if (hover == _hover) return;
        _hover = hover;
        Apply();
    }

    private void Apply()
    {
        bool open = !_idle || _hover || IsMouseCaptureWithin;
        ContentArea.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        IdleIcon.Visibility = _idle ? Visibility.Visible : Visibility.Collapsed;
        Pill.Height = open ? double.NaN : 5;
        Pill.MinWidth = open ? Math.Min(MaxWidth, 640) : 120;
        Pill.CornerRadius = new CornerRadius(0, 0, open ? 20 : 3, open ? 20 : 3);
        Pill.Padding = open ? new Thickness(12, 10, 12, 6) : new Thickness(0);
    }

    private void OnPanel(object sender, RoutedEventArgs e) => _togglePanel("");
    private void OnHistory(object sender, RoutedEventArgs e) => _togglePanel("history");
    private void OnMore(object sender, RoutedEventArgs e) => _togglePanel("more");
    private void OnSettings(object sender, RoutedEventArgs e) => Dispatcher.InvokeAsync(_openSettings);
}
