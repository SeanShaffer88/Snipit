using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Snipit.Core;

namespace Snipit;

/// <summary>Every user-facing option (charter: toggles for everything, tooltip on every control).</summary>
internal sealed class SettingsWindow : Window
{
    private Preferences _prefs;
    private readonly Func<Preferences, string?> _apply;
    private readonly Action<string>? _warn;
    private readonly HotkeyManager _hotkeys;
    private readonly Func<string?> _retryHotkey;
    private readonly ComboBox _hotkeyChoice = new();
    private readonly TextBlock _hotkeyStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly TextBlock _hotkeyAdvice = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly Button _testHotkey = new() { Content = "Test current shortcut", Padding = new Thickness(8, 4, 8, 4) };
    private readonly Button _finishHotkeyTest = new() { Content = "Finish test and resume capture", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button _registerHotkey = new() { Content = "Retry current shortcut", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 6, 0, 0) };
    private SettingsSectionNavigation? _settingsNavigation;
    private Action? _refreshLayout;
    private readonly List<AdaptiveSettingsForm> _forms = new();
    private readonly TextBox _folder = new(), _fixW = new(), _fixH = new(), _interval = new(), _extEditor = new(), _ffmpeg = new();
    private readonly TextBox _filePattern = new() { MaxLength = NamePattern.MaxLength }, _folderPattern = new() { MaxLength = NamePattern.MaxLength };
    private readonly TextBlock _presetInfo = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Button _useLast = new() { Content = "Use last capture region", Padding = new Thickness(8, 3, 8, 3) };
    private int[]? _presetRect;
    private readonly ComboBox _wfCapture = new(), _wfRecording = new();
    private readonly Button _wfManage = new() { Content = "Manage workflows…", Padding = new Thickness(8, 3, 8, 3) };
    private List<WorkflowDef> _workflows = new();
    private readonly ComboBox _format = new(), _target = new(), _delay = new(), _matte = new(), _effect = new(), _launcherStyle = new();
    private readonly ComboBox _ocrEngine = new();
    private readonly RadialLayoutEditor _radialEditor;
    private readonly SettingsChrome _chrome;
    private readonly ComboBox _theme = new(), _accent = new();
    private readonly ContentControl _appearancePreview = new() { Margin = new Thickness(0, 12, 0, 0), IsHitTestVisible = false, Focusable = false };
    private readonly TextBox _lensFolder = new();
    private readonly CheckBox _startAtLogin = new() { Content = "Start at login" };
    private readonly bool? _initialStartAtLogin;
    private readonly CheckBox _toasts = new() { Content = "Show notifications" };
    private readonly CheckBox _contrast = new() { Content = "High-contrast highlight" };
    private readonly CheckBox _copyText = new() { Content = "Copy text after capture" };
    private readonly CheckBox _redact = new() { Content = "Redact sensitive text" };
    private readonly Slider _dim = new() { Minimum = 20, Maximum = 90, MaxWidth = 200, TickFrequency = 10, IsSnapToTickEnabled = false };
    private readonly TextBlock _error = new() { Foreground = TesselTheme.Danger, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

    public SettingsWindow(Preferences prefs, Func<Preferences, string?> apply, HotkeyManager hotkeys, Func<string?> retryHotkey, Action<string>? warn = null)
    {
        _prefs = prefs; _apply = apply; _warn = warn;
        _chrome = new(prefs.LauncherTheme, prefs.LauncherAccent);
        _hotkeys = hotkeys; _retryHotkey = retryHotkey;
        _hotkeyChoice.ItemsSource = CaptureHotkey.Choices.Select(c => c.Name).ToArray();
        _hotkeyChoice.SelectedItem = CaptureHotkey.Parse(prefs.LauncherHotkey).Name;
        _hotkeyChoice.ToolTip = "Select one capture shortcut, then Save. Print Screen is the default.";
        _testHotkey.ToolTip = "Tests only the currently registered shortcut, without taking a screenshot.";
        _finishHotkeyTest.ToolTip = "Dismiss the diagnostic result and resume normal capture shortcut behavior.";
        _finishHotkeyTest.Click += (_, _) => _hotkeys.CancelTest();
        _registerHotkey.ToolTip = "Release and register the saved shortcut again, without changing other settings.";
        AutomationProperties.SetLiveSetting(_hotkeyStatus, AutomationLiveSetting.Polite);
        _testHotkey.Click += (_, _) =>
        {
            if (_hotkeys.Session.Delivery == HotkeyDelivery.Testing) _hotkeys.CancelByUser();
            else if (IsActive) _hotkeys.BeginTest();
        };
        _registerHotkey.Click += (_, _) =>
        {
            string? warning = _retryHotkey();
            SetError(warning);
            RefreshHotkeys();
        };
        _hotkeys.StatusChanged += RefreshHotkeys;
        Deactivated += (_, _) => _hotkeys.InterruptTest();
        Closed += (_, _) => { _hotkeys.StatusChanged -= RefreshHotkeys; _hotkeys.CancelTest(); };
        RefreshHotkeys();
        Title = "Snipit settings";
        Rect workArea = SystemParameters.WorkArea;
        Width = Math.Min(840, workArea.Width);
        Height = Math.Min(680, workArea.Height);
        MinWidth = Math.Min(400, Width);
        MinHeight = Math.Min(320, Height);
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;

        _format.ItemsSource = ImageFormats.All;
        _target.ItemsSource = new[] { "Current monitor", "All monitors" };
        _delay.ItemsSource = DelayCycle.Steps;
        _launcherStyle.ItemsSource = new[] { "Radial menu (at pointer)", "Classic capture bar" };
        _launcherStyle.SelectedIndex = LauncherActions.SanitizeStyle(prefs.CaptureLauncherStyle) == LauncherActions.Bar ? 1 : 0;
        _launcherStyle.ToolTip = "Choose the launcher used by Capture and Print Screen. Customize the tools in the Radial menu section. Quick Mode still captures immediately.";
        _radialEditor = new RadialLayoutEditor(prefs.RadialToolIds, prefs.RadialOuterCount, prefs.LauncherTheme, prefs.LauncherAccent);
        _theme.ItemsSource = LauncherAppearance.Themes;
        AutomationProperties.SetName(_theme, "Theme");
        _theme.SelectedItem = LauncherAppearance.Theme(prefs.LauncherTheme);
        _theme.ToolTip = "Dark, Light, or use the Windows app appearance when opening a Snipit launcher or Settings.";
        _accent.ItemsSource = LauncherAppearance.Accents;
        AutomationProperties.SetName(_accent, "Accent color");
        _accent.SelectedItem = LauncherAppearance.Accent(prefs.LauncherAccent);
        _accent.ToolTip = "Choose a readable accent for launcher selections and Settings. High Contrast always uses Windows colors.";
        _theme.SelectionChanged += (_, _) => RefreshAppearancePreview();
        _accent.SelectionChanged += (_, _) => RefreshAppearancePreview();
        RefreshAppearancePreview();
        _matte.ItemsSource = new[] { "Transparent", "Black", "White" };
        _effect.ItemsSource = AutoEffects.All;
        _ocrEngine.ItemsSource = new[] { "Windows OCR", "LensText" };
        _ocrEngine.SelectedIndex = OcrEngineChoice.Parse(prefs.OcrEngine) == OcrEngineKind.LensText ? 1 : 0;
        _ocrEngine.ToolTip = "The engine that reads text in Text mode and in Copy text after capture. Windows OCR ships with Windows. LensText is optional: put lenstext.dll and its tessdata folder in the LensText folder. If LensText cannot start, Windows OCR reads the capture and the result says so.";
        _lensFolder.Text = prefs.LensTextFolder; _lensFolder.ToolTip = "The folder that holds lenstext.dll and its tessdata folder. Empty = look in the lenstext folder beside Snipit, then beside Snipit itself.";

        _folder.Text = prefs.OutputFolder; _folder.ToolTip = "Where captures are saved. Empty = your Pictures folder. A folder inside portable Data follows the package when moved.";
        _filePattern.Text = prefs.CaptureNamePattern;
        _filePattern.ToolTip = "Leave empty to keep the usual names. Try Shot-{date}-{n}. Snipit adds the file extension.";
        _folderPattern.Text = prefs.CaptureFolderPattern;
        _folderPattern.ToolTip = "A folder below the output folder. Try {yyyy}/{MM}. Leave empty to save directly in the output folder.";
        _extEditor.Text = prefs.ExternalEditorPath; _extEditor.ToolTip = "Path to an image editor program (for example paint.net or GIMP). The viewer's Open in editor button opens the saved capture in it. Empty = none.";
        _ffmpeg.Text = prefs.FfmpegPath; _ffmpeg.ToolTip = "Path to your own ffmpeg.exe, used instead of the bundled FFmpeg for exports. Empty = the bundled copy.";
        _format.SelectedItem = prefs.ImageFormat; _format.ToolTip = "File format for saved captures. PNG and TIFF keep transparency; JPEG, BMP, GIF and PDF drop it. A still GIF is a single frame; interval captures in GIF become one animated file. PDF holds one image, losslessly.";
        _presetRect = prefs.PresetRect;
        _presetInfo.ToolTip = "The current preset region, in screen pixels. Use the last capture region to change it.";
        _useLast.ToolTip = "Sets the preset region to the rectangle of your most recent capture.";
        _useLast.Click += (_, _) =>
        {
            if (_prefs.LastCaptureRect is { Length: 4 } r) { _presetRect = (int[])r.Clone(); }
            UpdatePresetLabel();
        };
        UpdatePresetLabel();
        _workflows = prefs.Workflows.Select(w => new WorkflowDef { Name = w.Name, ApplyTo = w.ApplyTo, Steps = new List<string>(w.Steps) }).ToList();
        RefreshWorkflowCombos(prefs.CaptureWorkflow, prefs.RecordingWorkflow);
        _wfCapture.ToolTip = "Choose the saved workflow to run after a capture, or none.";
        _wfRecording.ToolTip = "Choose the saved workflow to run after a recording, or none.";
        _wfManage.ToolTip = "Create and edit the named workflows that can run after a capture or a recording.";
        _wfManage.Click += (_, _) =>
        {
            var win = new WorkflowWindow(_workflows) { Owner = this };
            if (win.ShowDialog() == true)
            {
                _workflows = win.Result;
                RefreshWorkflowCombos(SelectedWorkflow(_wfCapture), SelectedWorkflow(_wfRecording));
            }
        };
        _fixW.Text = prefs.FixedWidth.ToString(); _fixW.ToolTip = "Width in pixels of the fixed-size region (16 to 16384).";
        _fixH.Text = prefs.FixedHeight.ToString(); _fixH.ToolTip = "Height in pixels of the fixed-size region (16 to 16384).";
        _interval.Text = prefs.IntervalSeconds.ToString(); _interval.ToolTip = "Seconds between frames for interval capture (1 to 86400). Start it from the tray menu.";
        _target.SelectedIndex = prefs.FullScreenTarget == "AllMonitors" ? 1 : 0; _target.ToolTip = "What Print Screen captures in Quick Mode and what Full screen now captures.";
        _delay.SelectedItem = prefs.DefaultDelaySeconds; _delay.ToolTip = "Capture countdown in seconds. Quick Mode bypasses it.";
        _matte.SelectedItem = prefs.MatteColor; _matte.ToolTip = "Fill for empty corners when monitors form an L-shape.";
        _effect.SelectedItem = AutoEffects.Sanitize(prefs.AutoEffect); _effect.ToolTip = "Applied automatically to every capture. Border draws a thin black frame; Grayscale converts to grey.";
        var (startAtLogin, startupWarning) = StartAtLogin.Read();
        _initialStartAtLogin = startAtLogin;
        _startAtLogin.IsChecked = startAtLogin == true;
        _startAtLogin.IsEnabled = startAtLogin.HasValue;
        string startupHelp = startupWarning ?? (startAtLogin.HasValue
            ? "Open Snipit automatically when you sign in to Windows."
            : "Available for installed copies of Snipit.");
        _startAtLogin.ToolTip = startupHelp;
        ToolTipService.SetShowOnDisabled(_startAtLogin, true);
        AutomationProperties.SetHelpText(_startAtLogin, startupHelp);
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Polite);
        SetError(startupWarning);
        _toasts.IsChecked = prefs.ShowToasts; _toasts.ToolTip = "Show notifications for other tools and errors. Routine screen captures are silent.";
        _copyText.IsChecked = prefs.CopyTextAfterCapture; _copyText.ToolTip = "Recognise the text in a capture with the built-in Windows OCR (fully offline) and copy it to the clipboard alongside the image. Off is much faster at capture time.";
        _redact.IsChecked = prefs.RedactAfterCapture; _redact.ToolTip = "Cover sensitive text that Snipit finds before it saves a capture. If the text check fails, Snipit does not save or copy the capture. This covers stills and interval frames, not screen recordings. Check the result before you share it.";
        _contrast.IsChecked = prefs.HighContrastHighlight; _contrast.ToolTip = "Thicker yellow highlight and opaque hint bars.";
        _dim.Value = prefs.DimmerOpacity * 100; _dim.ToolTip = "How dark the screen gets while picking.";

        Content = BuildLayout(startupWarning is null ? startupHelp : null);
        TesselTheme.ApplySettings(this, _chrome);
        RefreshAppearancePreview();
    }

    private void RefreshAppearancePreview()
    {
        string theme = LauncherAppearance.Theme(_theme.SelectedItem as string);
        string accent = LauncherAppearance.Accent(_accent.SelectedItem as string);
        var palette = new CompanionPalette(theme, accent);
        _radialEditor.PreviewAppearance(theme, accent);
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "Snipit  ·  Preview", FontSize = 15,
            FontWeight = FontWeights.SemiBold, Foreground = palette.Text, Tag = "keep", Margin = new Thickness(0, 0, 0, 8) });
        stack.Children.Add(new Border
        {
            Background = palette.Selection, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 7, 10, 7),
            Child = new TextBlock { Text = "Capture", Foreground = palette.SelectionText, Tag = "keep" },
        });
        stack.Children.Add(new TextBlock { Text = "Region   •   Window   •   Text Capture",
            Foreground = palette.Text, Tag = "keep", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 9, 0, 4) });
        _appearancePreview.Content = new Border
        {
            Background = palette.Surface, BorderBrush = palette.Edge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = stack,
        };
    }

    private Grid BuildLayout(string? startupHelp)
    {
        bool highContrast = SystemParameters.HighContrast;
        Brush rail = highContrast ? SystemColors.WindowBrush : _chrome.Rail;
        Brush panel = highContrast ? SystemColors.WindowBrush : _chrome.Panel;
        Brush edge = highContrast ? SystemColors.WindowTextBrush : _chrome.Edge;

        var heading = new TextBlock { Text = "Settings", FontSize = 22, FontWeight = FontWeights.SemiBold };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        heading.VerticalAlignment = VerticalAlignment.Center;
        var header = new Border { Background = panel, BorderBrush = edge, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 8, 16, 8), Child = heading };

        var sections = new SettingsSectionNavigation();
        _settingsNavigation = sections;
        var navigation = sections.Rail;
        navigation.BorderThickness = new Thickness(0);
        navigation.Background = rail;
        navigation.Padding = new Thickness(7, 10, 7, 10);
        navigation.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ScrollViewer.SetHorizontalScrollBarVisibility(navigation, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(navigation, ScrollBarVisibility.Auto);
        if (!highContrast) navigation.ItemContainerStyle = _chrome.NavigationItemStyle;
        sections.Compact.VerticalAlignment = VerticalAlignment.Center;
        var compactBorder = new Border { Background = rail, BorderBrush = edge,
            BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 4, 16, 4),
            Child = sections.Compact, Visibility = Visibility.Collapsed };

        var pageHost = new Grid();
        var pages = new List<UIElement>();
        void AddPage(string title, UIElement content)
        {
            sections.Add(title);
            var caption = new TextBlock
            {
                Text = title, FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14),
            };
            AutomationProperties.SetHeadingLevel(caption, AutomationHeadingLevel.Level2);
            var page = new StackPanel { Margin = new Thickness(SettingsLayoutPolicy.Margin, 14, SettingsLayoutPolicy.Margin, 14), Visibility = Visibility.Collapsed };
            page.Children.Add(caption);
            page.Children.Add(content);
            pages.Add(page);
            pageHost.Children.Add(page);
        }

        StackPanel Sections(params UIElement[] cards)
        {
            var stack = new StackPanel();
            foreach (var card in cards) stack.Children.Add(card);
            return stack;
        }
        GroupBox Card(string title, UIElement content) => _chrome.Card(title, content);

        var general = new StackPanel();
        AddToggle(general, _startAtLogin);
        if (startupHelp is not null)
        {
            general.Children.Add(new TextBlock
            {
                Text = startupHelp, Foreground = highContrast ? SystemColors.WindowTextBrush : _chrome.Muted,
                Tag = "keep", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 0, 0, 8),
            });
        }
        AddToggle(general, _toasts);
        AddPage("General", Card("Startup and notifications", general));

        var selection = new StackPanel();
        selection.Children.Add(FormRows(("Gap fill", _matte), ("Dimmer darkness", _dim)));
        AddToggle(selection, _contrast);
        var privacy = new StackPanel();
        AddToggle(privacy, _copyText);
        AddToggle(privacy, _redact);
        privacy.Children.Add(FormRows(("OCR engine", _ocrEngine), ("LensText folder", _lensFolder)));
        AddPage("Capture", Sections(
            Card("Launcher and timing", FormRows(("Capture launcher", _launcherStyle),
                ("Full-screen target", _target), ("Default delay (s)", _delay), ("Interval (seconds)", _interval))),
            Card("Region", FormRows(("Preset region", _presetInfo), (null, _useLast),
                ("Fixed region width", _fixW), ("Fixed region height", _fixH))),
            Card("Selection appearance", selection),
            Card("Text and privacy", privacy)));
        AddPage("Radial menu", Card("Preview and tool assignments", _radialEditor));

        var hotkeys = new StackPanel();
        hotkeys.Children.Add(new TextBlock
        {
            Text = "The shortcut opens your selected launcher. Quick Mode still captures immediately. Select a different shortcut and Save to apply it.",
            Foreground = highContrast ? SystemColors.WindowTextBrush : _chrome.Muted, Tag = "keep",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
        });
        hotkeys.Children.Add(FormRows(("Capture shortcut", _hotkeyChoice)));
        var diagnosis = new StackPanel();
        diagnosis.Children.Add(_hotkeyStatus);
        diagnosis.Children.Add(_testHotkey);
        diagnosis.Children.Add(_finishHotkeyTest);
        diagnosis.Children.Add(_registerHotkey);
        diagnosis.Children.Add(_hotkeyAdvice);
        diagnosis.Children.Add(new TextBlock
        {
            Text = "Capture is always available from the tray menu, even when the keyboard shortcut is unavailable.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
        AddPage("Hotkeys", Sections(Card("Capture shortcut", hotkeys), Card("Shortcut diagnostics", diagnosis)));
        AddPage("Editor", Card("Editing tools", FormRows(("Auto effect", _effect), ("External editor", _extEditor))));
        AddPage("Output", Sections(
            Card("Save captures", FormRows(("Output folder", _folder), ("Image format", _format),
                ("File name pattern", _filePattern), ("Subfolder pattern", _folderPattern))),
            Card("Video export", FormRows(("FFmpeg override", _ffmpeg)))));
        AddPage("Workflows", Card("Automatic actions", FormRows(("After capture", _wfCapture),
            ("After recording", _wfRecording), (null, _wfManage))));
        var appearance = new StackPanel();
        appearance.Children.Add(new TextBlock
        {
            Text = "Personalize the radial menu, classic capture bar, tray command palette and Settings. Preview your choices here; Save applies them the next time a surface opens. Editor and capture overlays retain their own colors. Windows High Contrast takes precedence.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        });
        appearance.Children.Add(FormRows(("Theme", _theme), ("Accent color", _accent)));
        appearance.Children.Add(_appearancePreview);
        AddPage("Appearance", Card("Theme and accent", appearance));

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Content = pageHost,
        };
        AutomationProperties.SetName(scroll, "Current settings section");
        UIElement? visiblePage = null;
        sections.Selected += index =>
        {
            if (navigation.Items[index] as string != "Hotkeys") _hotkeys.CancelTest();
            if (visiblePage is not null) visiblePage.Visibility = Visibility.Collapsed;
            visiblePage = pages[index];
            visiblePage.Visibility = Visibility.Visible;
            scroll.ScrollToTop();
        };
        sections.Select(0);
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SettingsLayoutPolicy.RailWidth) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var railBorder = new Border { Background = rail, BorderBrush = edge, BorderThickness = new Thickness(0, 0, 1, 0), Child = navigation };
        Grid.SetColumn(scroll, 1);
        body.Children.Add(railBorder);
        body.Children.Add(scroll);

        var ok = new Button { Content = "Save", IsDefault = true, MinWidth = 82, MinHeight = 32, ToolTip = "Apply and store settings." };
        var cancel = new Button { Content = "Cancel", MinWidth = 82, MinHeight = 32, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Close without changes." };
        if (!highContrast)
        {
            ok.Tag = cancel.Tag = "keep";
            ok.Style = _chrome.PrimaryButtonStyle;
            cancel.Style = _chrome.ButtonStyle;
        }
        ok.Click += (_, _) => Commit();
        cancel.Click += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        _error.Margin = new Thickness(0);
        _error.Foreground = highContrast ? SystemColors.WindowTextBrush : _chrome.Danger;
        _error.Tag = "keep";
        var warningScroll = new ScrollViewer
        {
            Content = _error, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = true, Padding = new Thickness(16, 0, 16, 0),
            Visibility = _error.Visibility,
        };
        AutomationProperties.SetName(warningScroll, "Settings warning");
        AutomationProperties.SetHelpText(warningScroll, "Scroll to read the full warning when space is limited.");
        var footer = new Border { Background = panel, BorderBrush = edge, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 8, 16, 8), Child = buttons };
        buttons.VerticalAlignment = VerticalAlignment.Center;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SettingsLayoutPolicy.HeaderHeight) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SettingsLayoutPolicy.FooterHeight) });
        Grid.SetRow(compactBorder, 1);
        Grid.SetRow(body, 2);
        Grid.SetRow(warningScroll, 3);
        Grid.SetRow(footer, 4);
        root.Children.Add(header);
        root.Children.Add(compactBorder);
        root.Children.Add(body);
        root.Children.Add(warningScroll);
        root.Children.Add(footer);

        SettingsLayoutPolicy.Layout? previous = null;
        void Reflow()
        {
            if (root.ActualWidth <= 0 || root.ActualHeight <= 0) return;
            var layout = SettingsLayoutPolicy.Calculate(root.ActualWidth, root.ActualHeight,
                _error.Visibility == Visibility.Visible);
            if (previous == layout) return;
            previous = layout;

            body.ColumnDefinitions[0].Width = new GridLength(layout.HasRail ? SettingsLayoutPolicy.RailWidth : 0);
            root.RowDefinitions[0].Height = new GridLength(layout.Header);
            root.RowDefinitions[1].Height = new GridLength(layout.Navigation);
            root.RowDefinitions[3].Height = new GridLength(layout.Warning);
            root.RowDefinitions[4].Height = new GridLength(layout.Footer);
            // Reveal the destination navigation before moving focus off the
            // previous one. The selected page and scroll position stay put.
            if (layout.HasRail) railBorder.Visibility = Visibility.Visible;
            else compactBorder.Visibility = Visibility.Visible;
            sections.UseRail(layout.HasRail);
            railBorder.Visibility = layout.HasRail ? Visibility.Visible : Visibility.Collapsed;
            compactBorder.Visibility = layout.HasRail ? Visibility.Collapsed : Visibility.Visible;
            warningScroll.Visibility = _error.Visibility;
            foreach (var form in _forms) form.SetInlineAllowed(layout.InlineRows);
            _radialEditor.SetPairingAllowed(layout.PairedRadial);
        }
        _refreshLayout = Reflow;
        root.SizeChanged += (_, _) => Reflow();
        root.Loaded += (_, _) => Reflow();
        return root;
    }

    public void ShowHotkeys()
    {
        _settingsNavigation?.Select("Hotkeys");
    }

    private void RefreshHotkeys()
    {
        var session = _hotkeys.Session;
        _hotkeyStatus.Text = _hotkeys.OverrideWarning is { } warning ? session.Status + "\n" + warning : session.Status;
        _testHotkey.IsEnabled = session.ActiveId.HasValue && !session.CleanupId.HasValue;
        _testHotkey.Content = session.Delivery == HotkeyDelivery.Testing ? "Cancel shortcut test" :
            session.DiagnosticActive ? "Test again" : "Test current shortcut";
        bool resultActive = session.DiagnosticActive && session.Delivery != HotkeyDelivery.Testing;
        _finishHotkeyTest.Visibility = resultActive ? Visibility.Visible : Visibility.Collapsed;
        if (resultActive) _hotkeyStatus.Text += "\nTest result active. The capture shortcut is paused until you finish the test or leave this page.";
        _registerHotkey.IsEnabled = session.Delivery != HotkeyDelivery.Testing && !session.CleanupId.HasValue &&
            (!session.ActiveId.HasValue || session.Delivery is HotkeyDelivery.TimedOut or HotkeyDelivery.Interrupted || _hotkeys.OverrideWarning is not null);
        _hotkeyAdvice.Text = "Registration alone does not prove the key reaches Snipit. Test it here if it does not open the menu.";
        if (session.Delivery == HotkeyDelivery.Interrupted)
            _hotkeyAdvice.Text = "Return to this window and test again, or finish the test to resume capture. If another capture tool opened when you pressed the shortcut, review its shortcut settings. Snipit does not monitor other keys or identify which app received them.";
        if (session.Delivery == HotkeyDelivery.HandedBack && session.Choice.Name == CaptureHotkey.Default)
            _hotkeyAdvice.Text = "To return Print Screen to Snipit, open Windows Settings > Accessibility > Keyboard and turn the Print Screen screen-snipping switch off. Return here, select Retry current shortcut, then test again.";
        if (session.Delivery is HotkeyDelivery.RegistrationFailed or HotkeyDelivery.TimedOut)
        {
            _hotkeyAdvice.Text = "Snipit cannot identify the blocking app. Check any other capture utility's shortcut settings.";
            if (session.Choice.Name == CaptureHotkey.Default)
            {
                _hotkeyAdvice.Text += "\nFor Print Screen: first use Give Print Screen back in the Snipit tray menu to restore Snipit's saved Windows setting. Then open Windows Settings > Accessibility > Keyboard and turn the Print Screen screen-snipping switch off. Return here and select Retry current shortcut, then test again. If Windows still intercepts it, choose an alternate shortcut or use tray Capture.";
                // A matching name in this session is a hint only, not an identity or ownership check.
                if (CurrentSessionTopbar())
                    _hotkeyAdvice.Text += " A process named topbar is running in this session.";
                _hotkeyAdvice.Text += " If you use WinRust, check Bar settings > Screenshots > Intercept Win+Shift+S / PrtSc. Snipit does not change those settings.";
            }
        }
    }

    private static bool CurrentSessionTopbar()
    {
        try
        {
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            var candidates = System.Diagnostics.Process.GetProcessesByName("topbar");
            try { return candidates.Any(p => p.SessionId == self.SessionId); }
            finally { foreach (var p in candidates) p.Dispose(); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        { return false; }
    }

    private static void AddToggle(Panel panel, CheckBox toggle)
    {
        string name = (string)toggle.Content;
        AutomationProperties.SetName(toggle, name);
        if (toggle.ToolTip is string help && string.IsNullOrEmpty(AutomationProperties.GetHelpText(toggle)))
            AutomationProperties.SetHelpText(toggle, help);
        toggle.Content = new TextBlock { Text = name, Tag = "keep", TextWrapping = TextWrapping.Wrap };
        toggle.MinHeight = 28;
        toggle.Margin = new Thickness(0, 0, 0, 4);
        toggle.VerticalContentAlignment = VerticalAlignment.Center;
        panel.Children.Add(toggle);
    }

    private AdaptiveSettingsForm FormRows(params (string? Label, FrameworkElement Field)[] rows)
    {
        var form = new AdaptiveSettingsForm();
        _forms.Add(form);
        foreach (var (label, field) in rows)
            form.AddRow(label is null ? null : new TextBlock { Text = label }, field);
        return form;
    }

    private void SetError(string? message)
    {
        _error.Text = message ?? "";
        _error.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        _refreshLayout?.Invoke();
        if (_error.IsLoaded && _error.Visibility == Visibility.Visible)
        {
            _ = Dispatcher.InvokeAsync(() =>
            {
                _error.BringIntoView();
                UIElementAutomationPeer.FromElement(_error)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void UpdatePresetLabel() =>
        _presetInfo.Text = _presetRect is { Length: 4 } r ? $"{r[0]}, {r[1]} · {r[2]} × {r[3]} px" : "Not set";

    private void RefreshWorkflowCombos(string? capture, string? recording)
    {
        foreach (var (combo, selected) in new[] { (_wfCapture, capture), (_wfRecording, recording) })
        {
            combo.Items.Clear();
            combo.Items.Add("(none)");
            foreach (var w in _workflows) combo.Items.Add(w.Name);
            combo.SelectedItem = selected is not null && combo.Items.Contains(selected) ? selected : "(none)";
        }
    }

    private static string SelectedWorkflow(ComboBox combo) =>
        combo.SelectedItem as string is { } s && s != "(none)" ? s : "";

    private void Commit()
    {
        // Start from a copy of what is stored so settings this window does not edit (recording
        // options, recording workflows, ...) are carried over instead of being reset to defaults.
        var p = _prefs.Clone();
        p.OutputFolder = _folder.Text.Trim();
        p.CaptureNamePattern = _filePattern.Text.Trim();
        p.CaptureFolderPattern = _folderPattern.Text.Trim();
        p.ImageFormat = (string)_format.SelectedItem;
        p.PresetRect = _presetRect;
        p.ExternalEditorPath = _extEditor.Text.Trim();
        p.FfmpegPath = _ffmpeg.Text.Trim();
        p.Workflows = _workflows;
        p.CaptureWorkflow = SelectedWorkflow(_wfCapture);
        p.RecordingWorkflow = SelectedWorkflow(_wfRecording);
        p.FullScreenTarget = _target.SelectedIndex == 1 ? "AllMonitors" : "CurrentMonitor";
        p.LauncherHotkey = _hotkeyChoice.SelectedItem as string ?? CaptureHotkey.Default;
        p.CaptureLauncherStyle = _launcherStyle.SelectedIndex == 1 ? LauncherActions.Bar : LauncherActions.Radial;
        p.RadialOuterCount = _radialEditor.OuterCount;
        p.RadialToolIds = _radialEditor.ToolIds;
        p.LauncherTheme = LauncherAppearance.Theme(_theme.SelectedItem as string);
        p.LauncherAccent = LauncherAppearance.Accent(_accent.SelectedItem as string);
        p.DefaultDelaySeconds = (int)_delay.SelectedItem;
        p.MatteColor = (string)_matte.SelectedItem;
        p.ShowToasts = _toasts.IsChecked == true;
        p.HighContrastHighlight = _contrast.IsChecked == true;
        p.DimmerOpacity = _dim.Value / 100;
        p.AutoEffect = (string)_effect.SelectedItem;
        p.CopyTextAfterCapture = _copyText.IsChecked == true;
        p.RedactAfterCapture = _redact.IsChecked == true;
        p.OcrEngine = OcrEngineChoice.Name(_ocrEngine.SelectedIndex == 1 ? OcrEngineKind.LensText : OcrEngineKind.WindowsOcr);
        p.LensTextFolder = _lensFolder.Text.Trim();
        // Per-field validation (owner field report, 2026-11-13): one bad field must
        // never discard the whole save — an invalid entry keeps its previous value
        // and is named in the warning, everything else applies and persists.
        var problems = new List<string>();
        if (!int.TryParse(_fixW.Text, out int fw) || !int.TryParse(_fixH.Text, out int fh)
            || fw is < FixedRegion.MinSize or > FixedRegion.MaxSize || fh is < FixedRegion.MinSize or > FixedRegion.MaxSize)
        { fw = _prefs.FixedWidth; fh = _prefs.FixedHeight; problems.Add($"Fixed region size must be {FixedRegion.MinSize} to {FixedRegion.MaxSize} pixels — kept {fw}×{fh}."); }
        if (!int.TryParse(_interval.Text, out int iv) || iv is < IntervalPlan.MinSeconds or > IntervalPlan.MaxSeconds)
        { iv = _prefs.IntervalSeconds; problems.Add($"Interval must be {IntervalPlan.MinSeconds} to {IntervalPlan.MaxSeconds} seconds — kept {iv}."); }
        p.FixedWidth = fw; p.FixedHeight = fh; p.IntervalSeconds = iv;
        string? warning = _apply(p);
        // The apply callback retains the old shortcut on conflict and saves other edits.
        // If this dialog stays open, use the now-current copy for subsequent saves.
        _prefs = p.Clone();
        if (warning is not null)
        {
            problems.Add(warning);
            _hotkeyChoice.SelectedItem = _prefs.LauncherHotkey;
        }
        bool startAtLogin = _startAtLogin.IsChecked == true;
        if (_initialStartAtLogin is bool initial && startAtLogin != initial
            && StartAtLogin.SetEnabled(startAtLogin) is { } startupWarning)
        {
            problems.Add(startupWarning);
            SetError(string.Join(" ", problems));
            return;
        }
        if (warning is not null)
        {
            // Leave the error visible even with notifications off.
            SetError(string.Join(" ", problems));
            return;
        }
        if (problems.Count > 0)
        {
            string msg = "Settings saved, with notes: " + string.Join(" ", problems);
            if (_warn is not null) _warn(msg); else SetError(msg);
        }
        Close();
    }
}
