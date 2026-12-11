using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace IconBreaker;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly List<Brick> _bricks = [];
    private readonly List<Ball> _balls = [];
    private readonly List<Particle> _particles = [];
    private readonly List<string> _stagePaths = [];
    private readonly Dictionary<string, ImageSource> _characterFrameCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, System.Media.SoundPlayer> _catchSoundCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Key> _keys = [];
    private Forms.Screen[] _screens = [];
    private int _screenIndex;
    private DateTime _lastFrame;
    private double _ballX, _ballY, _vx = 230, _vy = -330, _paddleX, _paddleY;
    private const double BallRadius = 15, PaddleWidth = 112, PaddleHeight = 13;
    private const double BoostDuration = 1.5;
    private const int MaximumBalls = 5, MaximumLevel = 5;
    private const double AssistDuration = 5, AssistCooldown = 15;
    private double _assistRemaining, _assistCooldown;
    private int _score, _lives = 3, _level = 1;
    private GameState _state = GameState.Ready;
    private bool _isBuilding, _closing;
    private bool _iconsGathered;
    private bool _settingsPending;
    private GameState _stateBeforeSettings = GameState.Ready;
    private double _gatherElapsed;
    private double _desktopIconRefresh;
    private double _boostRemaining;
    private double _ballStartX, _ballStartY;
    private double _characterFrameElapsed, _catchAnimationRemaining;
    private double _characterAnimationTime;
    private DateTime _lastMouseMoveAt;
    private int _characterFrameIndex, _paddleDirection = 1, _lastLayout = -1, _currentLayout;
    private CharacterMotionState _characterMotionState = CharacterMotionState.Idle;
    private string? _currentCharacterFrame;
    private const double GatherDuration = .82, GatherStagger = .006;
    private Image? _ballView;
    private ImageSource _ballIcon = FallbackIcon();
    private string? _ballPath;
    private Image? _paddleView;
    private CharacterDefinition _currentCharacter = CharacterCatalog[0];
    private double W => ActualWidth;
    private double H => ActualHeight;
    private double PaddleCollisionTop => _paddleY - 55;
    private const double CharacterVisualWidth = 150, CharacterVisualHeight = 150;
    private static readonly string[] LayoutNames = ["整齐阵列", "交错砖墙", "深V形", "大幅波浪", "菱形阵列", "双峰拱形", "对角阶梯", "随机错位"];

    private static readonly CharacterDefinition[] CharacterCatalog =
    [
        new("cxk", "cxk-ball", ["paddle_1.png", "paddle_2.png"], ["paddle2_2.png", "paddle3_2.png"], ["paddle2_1.png", "paddle3_1.png"], ["paddle4_2.png"], ["paddle4_1.png"], false),
        new("大肥鱼", "deepseek-whale", ["idle.png"], ["move.png"], ["move.png"], ["catch.png"], ["catch.png"], true),
        new("奶娃", "naiwa-chatpet", ["idle.png"], ["move.png"], ["move.png"],
            ["catch_01.png", "catch_02.png", "catch_03.png", "catch_04.png", "catch_05.png", "catch_06.png", "catch_07.png", "catch_08.png",
             "catch_09.png", "catch_10.png", "catch_11.png", "catch_12.png", "catch_13.png", "catch_14.png", "catch_15.png", "catch_16.png"],
            ["catch_01.png", "catch_02.png", "catch_03.png", "catch_04.png", "catch_05.png", "catch_06.png", "catch_07.png", "catch_08.png",
             "catch_09.png", "catch_10.png", "catch_11.png", "catch_12.png", "catch_13.png", "catch_14.png", "catch_15.png", "catch_16.png"], true, "laugh.wav")
    ];

    public MainWindow()
    {
        InitializeComponent();
        MinimizeAttachedConsole();
        VersionText.Text = UpdateService.CurrentVersionText;
        _timer.Tick += (_, _) => Frame();
        Loaded += (_, _) =>
        {
            _screens = Forms.Screen.AllScreens;
            _screenIndex = Math.Max(0, Array.FindIndex(_screens, screen => screen.Primary));
            MoveToSelectedScreen();
            UpdateMonitorButton();
            PopulateCharacterChoices();
            ResetGame();
            StartSilentUpdateCheck();
        };
        SizeChanged += (_, _) => { if (!_isBuilding && ActualWidth > 200) ResetBoard(); };
        Closing += (_, _) => { _closing = true; _timer.Stop(); DesktopIconVisibility.Restore(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DesktopIconVisibility.Restore();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => DesktopIconVisibility.Restore();
    }

    private void ResetGame()
    {
        _timer.Stop(); DesktopIconVisibility.Restore();
        _settingsPending = false;
        _score = 0; _lives = 3; _level = 1; _state = GameState.Ready; _boostRemaining = 0; _lastLayout = -1;
        _assistRemaining = 0; _assistCooldown = 0; AssistText.Visibility = Visibility.Collapsed;
        ApplyNewGameDifficulty();
        BoostText.Visibility = Visibility.Collapsed;
        _particles.Clear(); _iconsGathered = false; _gatherElapsed = 0;
        ScoreText.Text = "0000"; LivesText.Text = "♥ ♥ ♥";
        OverlayTitle.Text = "让桌面图标弹起来";
        OverlayDescription.Text = "选择 cxk、大肥鱼或奶娃作为接球角色，并设置小球图标和难度。桌面文件不会移动或删除。";
        PlayButton.Content = "开始游戏"; Overlay.Visibility = Visibility.Visible; PauseButton.Content = "暂停";
        ResetBoard();
    }

    private void ResetBoard()
    {
        if (W < 300 || H < 240) return;
        _isBuilding = true; GameLayer.Children.Clear(); _bricks.Clear(); _particles.Clear(); _balls.Clear();
        _paddleY = H - 58; _paddleX = Math.Clamp(_paddleX == 0 ? W / 2 : _paddleX, 70, W - 70);
        LoadDesktopBricks();
        _stagePaths.Clear(); _stagePaths.AddRange(_bricks.Select(b => b.Path));
        SelectBallIconFromSettings(); CreatePaddleAndBall(); PlaceBallOnPaddle();
        _isBuilding = false; DrawParticles(); UpdateStats();
    }

    private void LoadDesktopBricks()
    {
        var allPaths = DesktopPaths().Where(PathExists).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => System.IO.Path.GetFileName(p), StringComparer.CurrentCultureIgnoreCase).ToList();
        PopulateIconChoices(allPaths);
        if (allPaths.Count == 0) return;
        var slots = DesktopIconLayout.ReadSlots();
        var placed = PlaceBricksAtDesktopSlots(allPaths, slots);
        if (placed > 0)
        {
            RemainingText.Text = _bricks.Count.ToString();
            return;
        }
        LoadBricksInFallbackGrid(allPaths);
    }

    private int PlaceBricksAtDesktopSlots(IReadOnlyList<string> allPaths, IReadOnlyList<DesktopIconSlot> slots)
    {
        if (slots.Count == 0 || _screens.Length == 0) return 0;
        var screen = _screens[Math.Clamp(_screenIndex, 0, _screens.Length - 1)];
        var handle = new WindowInteropHelper(this).Handle;
        var clientOrigin = new PointInt();
        ClientToScreen(handle, ref clientOrigin);
        var fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var byDisplayName = new Dictionary<string, Queue<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in allPaths)
        {
            AddPathKey(byDisplayName, System.IO.Path.GetFileName(path), path);
            AddPathKey(byDisplayName, GetShellDisplayName(path), path);
            if (!Directory.Exists(path)) AddPathKey(byDisplayName, System.IO.Path.GetFileNameWithoutExtension(path), path);
        }
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in slots)
        {
            if (_bricks.Count >= 48) break;
            var centerX = slot.Bounds.Left + slot.Bounds.Width / 2;
            var centerY = slot.Bounds.Top + slot.Bounds.Height / 2;
            var work = screen.WorkingArea;
            if (centerX < work.Left || centerX >= work.Right || centerY < work.Top || centerY >= work.Bottom) continue;
            if (!byDisplayName.TryGetValue(NormalizeLabel(slot.Name), out var candidates)) continue;
            while (candidates.Count > 0 && used.Contains(candidates.Peek())) candidates.Dequeue();
            if (candidates.Count == 0) continue;
            var path = candidates.Dequeue(); used.Add(path);
            var localTopLeft = fromDevice.Transform(new Point(slot.Bounds.Left - clientOrigin.X, slot.Bounds.Top - clientOrigin.Y));
            var logicalSize = fromDevice.Transform(new Vector(slot.Bounds.Width, slot.Bounds.Height));
            var cellW = Math.Clamp(logicalSize.X - 6, 68, 94); var cellH = Math.Clamp(logicalSize.Y - 15, 60, 82);
            var x = localTopLeft.X + Math.Max(0, (logicalSize.X - cellW) / 2);
            var y = localTopLeft.Y + Math.Max(0, (logicalSize.Y - cellH) / 2);
            var card = BuildBrick(path, cellW, cellH, _bricks.Count);
            Canvas.SetLeft(card, x); Canvas.SetTop(card, y); GameLayer.Children.Add(card);
            _bricks.Add(new Brick(path, x, y, cellW, cellH, GetBrickHitPoints(_bricks.Count), card, _bricks.Count));
        }
        return _bricks.Count;
    }

    private void LoadBricksInFallbackGrid(IReadOnlyList<string> allPaths)
    {
        var cols = Math.Max(4, Math.Min(9, (int)((W - 70) / 92)));
        var gap = 10d; var cellW = Math.Min(82, (W - 56 - gap * (cols - 1)) / cols); var cellH = 72d;
        var startY = Math.Max(112, Math.Min(170, H * .22));
        var maxRows = Math.Max(2, (int)((H - startY - 125) / (cellH + gap)));
        var paths = allPaths.Take(Math.Min(48, cols * maxRows)).ToList();
        var gridW = cols * cellW + (cols - 1) * gap; var startX = (W - gridW) / 2;
        for (var i = 0; i < paths.Count; i++)
        {
            var path = paths[i]; var col = i % cols; var row = i / cols;
            var x = startX + col * (cellW + gap); var y = startY + row * (cellH + gap);
            var hp = GetBrickHitPoints(i);
            var card = BuildBrick(path, cellW, cellH, i);
            Canvas.SetLeft(card, x); Canvas.SetTop(card, y); GameLayer.Children.Add(card);
            _bricks.Add(new Brick(path, x, y, cellW, cellH, hp, card, i));
        }
        RemainingText.Text = _bricks.Count.ToString();
        if (_bricks.Count == 0)
        {
            OverlayDescription.Text = "桌面上没有找到可用文件或快捷方式。把项目放到桌面后点击“重开”。";
        }
    }

    private void PopulateIconChoices(IReadOnlyList<string> paths)
    {
        var previousBall = (BallIconComboBox.SelectedItem as IconChoice)?.Path;
        BallIconComboBox.Items.Clear();
        BallIconComboBox.Items.Add(new IconChoice("随机选择", null));
        foreach (var path in paths.Take(96))
        {
            var name = System.IO.Path.GetFileName(path);
            BallIconComboBox.Items.Add(new IconChoice(name, path));
        }
        BallIconComboBox.SelectedItem = BallIconComboBox.Items.Cast<IconChoice>().FirstOrDefault(x => x.Path == previousBall) ?? (IconChoice)BallIconComboBox.Items[0];
    }

    private void PopulateCharacterChoices()
    {
        PaddleCharacterComboBox.ItemsSource = CharacterCatalog;
        PaddleCharacterComboBox.SelectedItem = CharacterCatalog[0];
    }

    private void SelectBallIconFromSettings()
    {
        _ballIcon = FallbackIcon(); _ballPath = null;
        _ballStartX = W / 2; _ballStartY = H / 2;
        var choice = BallIconComboBox.SelectedItem as IconChoice;
        Brick? selected = choice?.Path is null
            ? (_bricks.Count == 0 ? null : _bricks[Random.Shared.Next(_bricks.Count)])
            : _bricks.FirstOrDefault(b => string.Equals(b.Path, choice.Path, StringComparison.OrdinalIgnoreCase));
        var path = choice?.Path ?? selected?.Path;
        if (path is null) return;
        _ballPath = path; _ballIcon = GetShellIcon(path);
        if (selected is not null)
        {
            _ballStartX = selected.X + selected.Width / 2;
            _ballStartY = selected.Y + selected.Height / 2;
            GameLayer.Children.Remove(selected.Card);
            _bricks.Remove(selected);
        }
        RemainingText.Text = _bricks.Count.ToString();
    }

    private int GetBrickHitPoints(int index)
    {
        var difficultyBonus = DifficultyComboBox.SelectedIndex switch { 0 => -1, 1 => 0, 2 => 1, 3 => 2, _ => 0 };
        return Math.Clamp(1 + ((_level - 1) / 2) + (index % 8 == 0 ? 1 : 0) + difficultyBonus, 1, 5);
    }

    private double DifficultySpeed => DifficultyComboBox.SelectedIndex switch { 0 => .82, 1 => 1, 2 => 1.22, 3 => 1.42, _ => 1 };

    private void ApplyNewGameDifficulty()
    {
        _level = 1; _vx = 230 * DifficultySpeed; _vy = -330 * DifficultySpeed;
        if (LevelText is not null) LevelText.Text = _level.ToString();
    }

    private static string NormalizeLabel(string? value) => string.IsNullOrWhiteSpace(value) ? "" : value.Trim();
    private static void AddPathKey(Dictionary<string, Queue<string>> map, string? label, string path)
    {
        var key = NormalizeLabel(label); if (key.Length == 0) return;
        if (!map.TryGetValue(key, out var queue)) map[key] = queue = new Queue<string>();
        if (!queue.Contains(path, StringComparer.OrdinalIgnoreCase)) queue.Enqueue(path);
    }

    private static string? GetShellDisplayName(string path)
    {
        var info = new ShFileInfo();
        _ = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiDisplayName);
        return info.szDisplayName;
    }

    private static IEnumerable<string> DesktopPaths()
    {
        var dirs = new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) };
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            IEnumerable<string> files; try { files = Directory.EnumerateFileSystemEntries(dir).ToArray(); } catch { continue; }
            foreach (var path in files) yield return path;
        }
    }

    private Border BuildBrick(string path, double width, double height, int index)
    {
        var hue = new[] { "#246C66", "#315B78", "#57477C", "#7C563A", "#74425E", "#3D667A" }[index % 6];
        var card = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hue)!) { Opacity = .88 }, BorderBrush = new SolidColorBrush(Color.FromArgb(125, 210, 240, 255)), BorderThickness = new Thickness(1), Padding = new Thickness(5) };
        card.Child = BuildBrickContent(path, width); card.ToolTip = System.IO.Path.GetFileName(path); return card;
    }

    private static StackPanel BuildBrickContent(string path, double width)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = new Image { Width = 34, Height = 34, Stretch = Stretch.Uniform, Source = GetShellIcon(path) };
        stack.Children.Add(icon);
        var label = new TextBlock { Text = System.IO.Path.GetFileName(path), FontSize = 10, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Width = width - 10, Margin = new Thickness(0, 3, 0, 0) };
        stack.Children.Add(label); return stack;
    }

    private static ImageSource GetShellIcon(string path)
    {
        var info = new ShFileInfo();
        var result = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
        if (result != IntPtr.Zero && info.hIcon != IntPtr.Zero)
        {
            try { var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(48, 48)); src.Freeze(); return src; }
            finally { DestroyIcon(info.hIcon); }
        }
        return FallbackIcon();
    }

    private static ImageSource FallbackIcon()
    {
        var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) { dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(132, 240, 203)), null, new Rect(4, 4, 40, 40), 8, 8); dc.DrawText(new FormattedText("▣", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Symbol"), 24, Brushes.DarkSlateGray, 1), new Point(10, 7)); }
        var bmp = new RenderTargetBitmap(48, 48, 96, 96, PixelFormats.Pbgra32); bmp.Render(visual); bmp.Freeze(); return bmp;
    }

    private void CreatePaddleAndBall()
    {
        _currentCharacter = PaddleCharacterComboBox.SelectedItem as CharacterDefinition ?? CharacterCatalog[0];
        PreloadCharacterFrames(_currentCharacter);
        _paddleView = new Image
        {
            Width = CharacterVisualWidth, Height = CharacterVisualHeight, Stretch = Stretch.Uniform,
            IsHitTestVisible = false, RenderTransformOrigin = new Point(.5, 1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(135, 255, 232), BlurRadius = 14, ShadowDepth = 0 }
        };
        var motionTransform = new TransformGroup();
        motionTransform.Children.Add(new ScaleTransform(1, 1));
        motionTransform.Children.Add(new RotateTransform(0));
        motionTransform.Children.Add(new TranslateTransform(0, 0));
        _paddleView.RenderTransform = motionTransform;
        _characterFrameIndex = 0; _characterFrameElapsed = 0; _catchAnimationRemaining = 0; _characterAnimationTime = 0; _characterMotionState = CharacterMotionState.Idle; _currentCharacterFrame = null;
        SetCharacterFrame(_currentCharacter.IdleFrames[0]);
        GameLayer.Children.Add(_paddleView); Panel.SetZIndex(_paddleView, 10);
        _ballView = CreateBallView();
    }

    private void PlaceBallOnPaddle() { _ballX = _paddleX; _ballY = PaddleCollisionTop - BallRadius - 3; PlacePaddle(); Place(_ballView, _ballX - 16, _ballY - 16); }

    /// <summary>当前设定的小球数量（1–5）。</summary>
    private int CurrentBallCount => Math.Clamp((BallCountComboBox?.SelectedIndex ?? 0) + 1, 1, MaximumBalls);

    private Image CreateBallView()
    {
        var view = new Image
        {
            Width = 32, Height = 32, Stretch = Stretch.UniformToFill, Source = _ballIcon,
            Clip = new EllipseGeometry(new Rect(0, 0, 32, 32)),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(135, 255, 232), BlurRadius = 18, ShadowDepth = 0 }
        };
        GameLayer.Children.Add(view); Panel.SetZIndex(view, 11);
        return view;
    }

    /// <summary>清掉场上多余的球，只保留用于待机/发球的那一颗。</summary>
    private void ClearBalls()
    {
        foreach (var ball in _balls)
            if (!ReferenceEquals(ball.View, _ballView)) GameLayer.Children.Remove(ball.View);
        _balls.Clear();
    }

    /// <summary>发球等待：球粘在角色手上，角色可以自由移动，直到玩家点击或按空格。</summary>
    private void HoldBallForServe(double dt)
    {
        var movingByKey = false;
        if (_keys.Contains(Key.Left) || _keys.Contains(Key.A)) { _paddleX -= 440 * dt; _paddleDirection = -1; movingByKey = true; }
        if (_keys.Contains(Key.Right) || _keys.Contains(Key.D)) { _paddleX += 440 * dt; _paddleDirection = 1; movingByKey = true; }
        _paddleX = Math.Clamp(_paddleX, PaddleWidth / 2 + 8, W - PaddleWidth / 2 - 8);
        var moving = movingByKey || DateTime.UtcNow - _lastMouseMoveAt < TimeSpan.FromMilliseconds(120);
        UpdateCharacterAnimation(dt, moving);
        PlaceBallOnPaddle();
    }
    private void PlacePaddle() => Place(_paddleView, _paddleX - CharacterVisualWidth / 2, _paddleY - CharacterVisualHeight + PaddleHeight);
    private static void Place(UIElement? element, double x, double y) { if (element is null) return; Canvas.SetLeft(element, x); Canvas.SetTop(element, y); }

    private ImageSource LoadCharacterFrame(string folder, string fileName)
    {
        var cacheKey = $"{folder}/{fileName}";
        if (_characterFrameCache.TryGetValue(cacheKey, out var cached)) return cached;
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "characters", folder, fileName);
        var bitmap = new BitmapImage();
        bitmap.BeginInit(); bitmap.UriSource = new Uri(path, UriKind.Absolute); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.EndInit(); bitmap.Freeze();
        _characterFrameCache[cacheKey] = bitmap;
        return bitmap;
    }

    private void PreloadCharacterFrames(CharacterDefinition character)
    {
        foreach (var frame in character.IdleFrames.Concat(character.MoveLeftFrames).Concat(character.MoveRightFrames)
                     .Concat(character.CatchLeftFrames).Concat(character.CatchRightFrames).Distinct(StringComparer.OrdinalIgnoreCase))
            _ = LoadCharacterFrame(character.Folder, frame);
        try { _ = GetCatchSound(character); } catch (Exception) { }
    }

    private System.Media.SoundPlayer? GetCatchSound(CharacterDefinition character)
    {
        var sound = character.CatchSound;
        if (string.IsNullOrEmpty(sound)) return null;
        var cacheKey = $"{character.Folder}/{sound}";
        if (_catchSoundCache.TryGetValue(cacheKey, out var cached)) return cached;
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "characters", character.Folder, sound);
        if (!System.IO.File.Exists(path)) return null;
        var player = new System.Media.SoundPlayer(path);
        player.Load();
        _catchSoundCache[cacheKey] = player;
        return player;
    }

    private void PlayCatchSound()
    {
        try
        {
            GetCatchSound(_currentCharacter)?.Play();
        }
        catch (Exception)
        {
            // 音频缺失或设备不可用时不影响游戏本身
        }
    }

    private void SetCharacterFrame(string fileName)
    {
        if (_paddleView is null) return;
        var key = $"{_currentCharacter.Folder}/{fileName}";
        if (!string.Equals(_currentCharacterFrame, key, StringComparison.OrdinalIgnoreCase))
        {
            _paddleView.Source = LoadCharacterFrame(_currentCharacter.Folder, fileName);
            _currentCharacterFrame = key;
        }
    }

    private void UpdateCharacterAnimation(double dt, bool moving)
    {
        if (_paddleView is null) return;
        string[] frames;
        double frameInterval;
        var nextState = _catchAnimationRemaining > 0 ? CharacterMotionState.Catch : moving ? CharacterMotionState.Move : CharacterMotionState.Idle;
        if (nextState != _characterMotionState)
        {
            _characterMotionState = nextState;
            _characterFrameElapsed = 0; _characterFrameIndex = 0;
        }
        if (_characterMotionState == CharacterMotionState.Catch)
        {
            frames = _paddleDirection < 0 ? _currentCharacter.CatchLeftFrames : _currentCharacter.CatchRightFrames;
            frameInterval = frames.Length > 1 ? 1d / 24 : .13;
        }
        else if (_characterMotionState == CharacterMotionState.Move)
        {
            frames = _paddleDirection < 0 ? _currentCharacter.MoveLeftFrames : _currentCharacter.MoveRightFrames;
            frameInterval = .14;
        }
        else
        {
            frames = _currentCharacter.IdleFrames;
            frameInterval = .48;
        }
        if (frames.Length == 0) return;
        SetCharacterFrame(frames[Math.Min(_characterFrameIndex, frames.Length - 1)]);
        ApplyCharacterPose(dt);
        _characterFrameElapsed += dt;
        if (_characterFrameElapsed >= frameInterval)
        {
            _characterFrameElapsed = 0;
            _characterFrameIndex = _characterMotionState == CharacterMotionState.Catch
                ? Math.Min(_characterFrameIndex + 1, frames.Length - 1)
                : (_characterFrameIndex + 1) % frames.Length;
        }
        _catchAnimationRemaining = Math.Max(0, _catchAnimationRemaining - dt);
    }

    private void ApplyCharacterPose(double dt)
    {
        if (_paddleView?.RenderTransform is not TransformGroup transform || transform.Children.Count < 3) return;
        _characterAnimationTime += dt;
        var scale = (ScaleTransform)transform.Children[0];
        var rotate = (RotateTransform)transform.Children[1];
        var translate = (TranslateTransform)transform.Children[2];
        scale.ScaleX = _currentCharacter.MirrorOnLeft && _paddleDirection < 0 ? -1 : 1;
        scale.ScaleY = _characterMotionState == CharacterMotionState.Catch ? 1.02 : 1;
        rotate.Angle = _characterMotionState == CharacterMotionState.Move ? Math.Sin(_characterAnimationTime * 18) * 2 : 0;
        translate.Y = _characterMotionState switch
        {
            CharacterMotionState.Idle => Math.Sin(_characterAnimationTime * 3.2) * 2,
            CharacterMotionState.Move => -Math.Abs(Math.Sin(_characterAnimationTime * 17)) * 4,
            CharacterMotionState.Catch => -2,
            _ => 0
        };
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsPending) { ApplySettingsAndResume(); return; }
        if (_state is GameState.Won or GameState.Lost)
        {
            DesktopIconVisibility.Restore(); ResetGame();
        }
        if (_state == GameState.Ready && !_iconsGathered)
        {
            ApplyNewGameDifficulty(); ResetBoard();
        }
        // 发球等待时球握在角色手里：关掉关卡提示后先让玩家自己移动角色选位置
        if (_state == GameState.Serve && Overlay.Visibility == Visibility.Visible)
        {
            Overlay.Visibility = Visibility.Collapsed;
            PlaceBallOnPaddle();
            ServeHint.Visibility = Visibility.Visible;
            _lastFrame = DateTime.UtcNow; _timer.Start(); Focus();
            return;
        }
        // 只有设置里换过角色时才重新应用，避免每次发球都重置动画
        if (_state == GameState.Serve
            && PaddleCharacterComboBox.SelectedItem is CharacterDefinition chosen
            && !ReferenceEquals(chosen, _currentCharacter))
            ApplyCharacterAndBallSelection();
        if (_state is GameState.Ready or GameState.Serve or GameState.Paused) Launch();
    }

    private void ApplyCharacterAndBallSelection()
    {
        _currentCharacter = PaddleCharacterComboBox.SelectedItem as CharacterDefinition ?? CharacterCatalog[0];
        PreloadCharacterFrames(_currentCharacter);
        _characterMotionState = CharacterMotionState.Idle;
        _characterFrameIndex = 0; _characterFrameElapsed = 0; _catchAnimationRemaining = 0; _currentCharacterFrame = null;
        SetCharacterFrame(_currentCharacter.IdleFrames[0]);
        ApplyBallIconDuringRound();
    }

    private void Launch()
    {
        if (_bricks.Count == 0) return;
        Overlay.Visibility = Visibility.Collapsed; PauseButton.Content = "暂停";
        if (_state == GameState.Paused)
        {
            _state = GameState.Playing; _lastFrame = DateTime.UtcNow; _timer.Start(); Focus(); return;
        }
        if (!_iconsGathered && _state == GameState.Ready)
        {
            BeginIconGather(); return;
        }
        StartBall();
    }

    private void BeginIconGather()
    {
        DesktopIconVisibility.Hide();
        var columns = Math.Clamp((int)Math.Round(W / 145), 10, 18);
        const double gapX = 12, gapY = 12, brickHeight = 68, top = 96;
        var brickWidth = Math.Clamp((W - 160 - gapX * (columns - 1)) / columns, 72, 104);
        var gridWidth = columns * brickWidth + (columns - 1) * gapX;
        var startX = (W - gridWidth) / 2;
        _currentLayout = ChooseRandomLayout();
        for (var i = 0; i < _bricks.Count; i++)
        {
            var brick = _bricks[i];
            brick.StartX = brick.X; brick.StartY = brick.Y;
            brick.StartWidth = brick.Width; brick.StartHeight = brick.Height;
            var target = GetLayoutPosition(i, columns, brickWidth, brickHeight, gapX, gapY, startX, top, _currentLayout);
            brick.TargetX = target.X;
            brick.TargetY = target.Y;
            brick.TargetWidth = brickWidth; brick.TargetHeight = brickHeight;
        } _gatherElapsed = 0; _state = GameState.Gathering;
        if (_paddleView is not null) _paddleView.Visibility = Visibility.Collapsed;
        if (_ballView is not null)
        {
            _ballX = _ballStartX; _ballY = _ballStartY;
            Place(_ballView, _ballX - 16, _ballY - 16);
            _ballView.Visibility = Visibility.Visible;
        }
        _lastFrame = DateTime.UtcNow; _timer.Start(); Focus();
    }

    private void StartBall()
    {
        ClearBoost();
        _state = GameState.Playing;
        ServeHint.Visibility = Visibility.Collapsed;
        if (_paddleView is not null) _paddleView.Visibility = Visibility.Visible;
        ClearBalls();
        // 发球位置由玩家移动角色决定，不强制回到屏幕中间
        var count = CurrentBallCount;
        var speed = DifficultySpeed;
        for (var i = 0; i < count; i++)
        {
            var view = i == 0 ? _ballView : CreateBallView();
            if (view is null) continue;
            view.Visibility = Visibility.Visible;
            var spread = (i - (count - 1) / 2.0) * 34;
            var x = Math.Clamp(_paddleX + spread, BallRadius + 2, W - BallRadius - 2);
            var y = PaddleCollisionTop - BallRadius - 3;
            var vx = (i % 2 == 0 ? 1 : -1) * (215 + i * 12) * speed;
            var vy = -(330 + i * 6) * speed;
            _balls.Add(new Ball(x, y, vx, vy, view));
            Place(view, x - 16, y - 16);
        }
        if (_balls.Count == 0) { _vx = 0; _vy = 0; PlaceBallOnPaddle(); }
        else { _ballX = _balls[0].X; _ballY = _balls[0].Y; _vx = _balls[0].Vx; _vy = _balls[0].Vy; }
        _lastFrame = DateTime.UtcNow; _timer.Start(); Focus();
    }
    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_state == GameState.Playing) { _state = GameState.Paused; _timer.Stop(); ClearBoost(); ShowOverlay("游戏已暂停", "按空格或点击继续。", "继续游戏"); PauseButton.Content = "继续"; }
        else if (_state == GameState.Paused) Launch();
    }
    private void Restart_Click(object sender, RoutedEventArgs e) { DesktopIconVisibility.Restore(); ResetGame(); }
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_state == GameState.Gathering) return;
        _stateBeforeSettings = _state;
        if (_state == GameState.Playing)
        {
            _state = GameState.Paused; _timer.Stop(); PauseButton.Content = "继续";
        }
        _settingsPending = true;
        ShowOverlay("游戏设置", "接球角色和球图标会立即替换，当前关卡、分数和生命保持不变。难度调整从下一局开始生效。", "应用并继续");
    }

    private void ApplySettingsAndResume()
    {
        _settingsPending = false;
        ApplyCharacterAndBallSelection();

        _state = _stateBeforeSettings;
        if (_state == GameState.Playing)
        {
            Overlay.Visibility = Visibility.Collapsed;
            PauseButton.Content = "暂停";
            _lastFrame = DateTime.UtcNow; _timer.Start(); Focus();
        }
        else if (_state == GameState.Paused)
        {
            ShowOverlay("游戏已暂停", "按空格或点击继续。", "继续游戏");
            PauseButton.Content = "继续";
        }
        else
        {
            Overlay.Visibility = Visibility.Collapsed;
            if (_state is GameState.Ready or GameState.Serve) Launch();
        }
    }

    private void ApplyBallIconDuringRound()
    {
        if (BallIconComboBox.SelectedItem is not IconChoice choice) return;
        var path = choice.Path;
        if (path is null)
        {
            var candidates = _stagePaths.Where(p => !string.Equals(p, _ballPath, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (candidates.Length == 0) return;
            path = candidates[Random.Shared.Next(candidates.Length)];
        }
        if (string.Equals(path, _ballPath, StringComparison.OrdinalIgnoreCase)) return;

        var selectedBrick = _bricks.FirstOrDefault(b => b.Alive && string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase));
        if (selectedBrick is not null && _ballPath is not null)
        {
            selectedBrick.Path = _ballPath;
            selectedBrick.Card.Child = BuildBrickContent(_ballPath, selectedBrick.Width);
            selectedBrick.Card.ToolTip = System.IO.Path.GetFileName(_ballPath);
        }
        _ballPath = path;
        _ballIcon = GetShellIcon(path);
        if (_ballView is not null) _ballView.Source = _ballIcon;
        foreach (var ball in _balls) ball.View.Source = _ballIcon;
    }

    private int ChooseRandomLayout()
    {
        var next = Random.Shared.Next(LayoutNames.Length);
        if (next == _lastLayout)
            next = (next + 1 + Random.Shared.Next(LayoutNames.Length - 1)) % LayoutNames.Length;
        _lastLayout = next;
        return next;
    }

    private (double X, double Y) GetLayoutPosition(int index, int columns, double brickWidth, double brickHeight, double gapX, double gapY, double startX, double top, int layout)
    {
        var column = index % columns;
        var row = index / columns;
        var stepX = brickWidth + gapX;
        var x = startX + column * stepX;
        var y = top + row * (brickHeight + gapY);
        var center = (columns - 1) / 2d;
        var normalized = columns <= 1 ? 0 : column / (double)(columns - 1);
        switch (layout)
        {
            case 1: // Staggered rows
                x += row % 2 == 0 ? 0 : stepX * .72;
                y += row * 9;
                break;
            case 2: // V formation
                y += Math.Abs(column - center) * 15;
                break;
            case 3: // Wave
                y += 58 + Math.Sin(normalized * Math.PI * 2 + row * .55) * 58;
                break;
            case 4: // Diamond offset
                x += row % 2 == 0 ? 0 : stepX * .52;
                y += Math.Abs(column - center) * 9;
                break;
            case 5: // Double arch
                y += (1 - Math.Abs(Math.Sin(normalized * Math.PI * 2))) * 72;
                break;
            case 6: // Diagonal staircase
                x += row * stepX * .34;
                y += column * 5 + row * 7;
                break;
            case 7: // Deterministic scattered rows with collision-safe offsets
                var seedValue = Math.Sin((index + 1) * 127.1 + (_level * 311.7)) * 43758.5453;
                var fraction = seedValue - Math.Floor(seedValue);
                x += (fraction - .5) * 12;
                y += (Math.Sin((index + 1) * 91.7 + _level * 23.4) - .5) * 30 + 15;
                break;
        }
        return (Math.Clamp(x, 12, Math.Max(12, W - brickWidth - 12)), Math.Max(top, y));
    }

    private void Monitor_Click(object sender, RoutedEventArgs e)
    {
        if (_screens.Length < 2) return;
        DesktopIconVisibility.Restore();
        _timer.Stop(); _state = GameState.Ready;
        _screenIndex = (_screenIndex + 1) % _screens.Length;
        MoveToSelectedScreen(); UpdateMonitorButton();
        Overlay.Visibility = Visibility.Visible;
        OverlayTitle.Text = "已切换显示器";
        OverlayDescription.Text = "图标位置已重新读取。点击开始，在当前显示器上继续。";
        PlayButton.Content = "开始游戏";
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ResetGame));
    }

    private void UpdateMonitorButton()
    {
        if (MonitorButton is null) return;
        MonitorButton.Content = $"屏幕 {_screenIndex + 1}/{Math.Max(1, _screens.Length)}";
        MonitorButton.IsEnabled = _screens.Length > 1;
    }

    private void MoveToSelectedScreen()
    {
        if (_screens.Length == 0) return;
        var area = _screens[Math.Clamp(_screenIndex, 0, _screens.Length - 1)].WorkingArea;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
            SetWindowPos(handle, new IntPtr(-1), area.Left, area.Top, area.Width, area.Height, SwpNoActivate);
    }

    private static void MinimizeAttachedConsole()
    {
        var console = GetConsoleWindow();
        if (console != IntPtr.Zero) ShowWindow(console, SwMinimize);
    }

    private void ShowOverlay(string heading, string body, string button)
    {
        OverlayTitle.Text = heading; OverlayDescription.Text = body; PlayButton.Content = button; Overlay.Visibility = Visibility.Visible;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        var firstPress = _keys.Add(e.Key);
        // 中文输入法开启时，字母键会以 Key.ImeProcessed 到达，这里解出真实按键；
        // 若输入法直接吞掉了该按键（收不到任何窗口消息），则靠右键 / F1 / 工具栏「开挂」按钮触发。
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key == Key.Escape) { if (_state == GameState.Playing) Pause_Click(sender, new RoutedEventArgs()); else Close(); e.Handled = true; }
        if (key is Key.Z or Key.F1) { ActivateAssist(); e.Handled = true; }
        if (e.Key == Key.Space)
        {
            if (_settingsPending) Play_Click(sender, new RoutedEventArgs());
            else if (_state == GameState.Serve) Play_Click(sender, new RoutedEventArgs());
            else if (_state is GameState.Ready or GameState.Paused) Launch();
            else if (_state == GameState.Playing && firstPress) ActivateBoost();
            e.Handled = true;
        }
    }
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); _keys.Remove(e.Key); }
    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        var previousX = _paddleX;
        var p = e.GetPosition(this); _paddleX = Math.Clamp(p.X, PaddleWidth / 2 + 8, W - PaddleWidth / 2 - 8);
        if (Math.Abs(_paddleX - previousX) > .5)
        {
            _paddleDirection = _paddleX < previousX ? -1 : 1;
            _lastMouseMoveAt = DateTime.UtcNow;
        }
        if (_state is GameState.Ready or GameState.Serve) PlaceBallOnPaddle();
    }

    private void GameArea_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (_state == GameState.Serve) { Focus(); Play_Click(sender, new RoutedEventArgs()); e.Handled = true; return; }
        if (_state != GameState.Playing) return;
        Focus(); ActivateBoost(); e.Handled = true;
    }

    private void ActivateBoost()
    {
        if (_state != GameState.Playing) return;
        _boostRemaining = BoostDuration;
        BoostText.Text = "加速 ×2  1.5s";
        BoostText.Visibility = Visibility.Visible;
    }

    private void ClearBoost()
    {
        _boostRemaining = 0;
        BoostText.Visibility = Visibility.Collapsed;
    }

    private void Frame()
    {
        if (_closing) return;
        var now = DateTime.UtcNow; var dt = Math.Clamp((now - _lastFrame).TotalSeconds, 0, .03); _lastFrame = now;
        if (_state is GameState.Gathering or GameState.Playing or GameState.Serve)
        {
            _desktopIconRefresh += dt;
            if (_desktopIconRefresh >= .75) { DesktopIconVisibility.Hide(); _desktopIconRefresh = 0; }
        }
        if (_state == GameState.Gathering) { AnimateIconGather(dt); return; }
        if (_state == GameState.Serve) { UpdateAssistTimer(dt); HoldBallForServe(dt); return; }
        if (_state != GameState.Playing) return;
        var movingByKey = false;
        if (_keys.Contains(Key.Left) || _keys.Contains(Key.A)) { _paddleX -= 440 * dt; _paddleDirection = -1; movingByKey = true; }
        if (_keys.Contains(Key.Right) || _keys.Contains(Key.D)) { _paddleX += 440 * dt; _paddleDirection = 1; movingByKey = true; }
        _paddleX = Math.Clamp(_paddleX, PaddleWidth / 2 + 8, W - PaddleWidth / 2 - 8);
        var moving = movingByKey || DateTime.UtcNow - _lastMouseMoveAt < TimeSpan.FromMilliseconds(120);
        var boosted = _boostRemaining > 0;
        if (boosted)
        {
            _boostRemaining = Math.Max(0, _boostRemaining - dt);
            BoostText.Text = $"加速 ×2  {_boostRemaining:0.0}s";
            if (_boostRemaining <= 0) BoostText.Visibility = Visibility.Collapsed;
        }
        UpdateAssistTimer(dt);
        if (UpdateBalls(dt, boosted)) return;
        UpdateCharacterAnimation(dt, moving); PlacePaddle();
    }

    /// <summary>推进所有小球；返回 true 表示本帧已经切到别的状态（过关、失球、结束）。</summary>
    private bool UpdateBalls(double dt, bool boosted)
    {
        var ballDt = dt * (boosted ? 2 : 1);
        var assist = _assistRemaining > 0;
        foreach (var ball in _balls.ToList())
        {
            var previousY = ball.Y;
            if (assist) SteerTowardBrick(ball, dt);
            ball.X += ball.Vx * ballDt; ball.Y += ball.Vy * ballDt;
            if (ball.X < BallRadius) { ball.X = BallRadius; ball.Vx = Math.Abs(ball.Vx); }
            if (ball.X > W - BallRadius) { ball.X = W - BallRadius; ball.Vx = -Math.Abs(ball.Vx); }
            if (ball.Y < BallRadius) { ball.Y = BallRadius; ball.Vy = Math.Abs(ball.Vy); }

            var crossedPaddleTop = previousY + BallRadius <= PaddleCollisionTop && ball.Y + BallRadius >= PaddleCollisionTop;
            var inPaddleRange = ball.X >= _paddleX - PaddleWidth / 2 && ball.X <= _paddleX + PaddleWidth / 2;
            if (assist && ball.Vy > 0 && crossedPaddleTop && !inPaddleRange)
            {
                // 外挂：不管落在哪，球都被角色“吸”回来，必定接住
                ball.X = Math.Clamp(ball.X, _paddleX - PaddleWidth / 2 + 8, _paddleX + PaddleWidth / 2 - 8);
                inPaddleRange = true;
            }
            if (ball.Vy > 0 && crossedPaddleTop && ball.Y - BallRadius <= _paddleY + PaddleHeight && inPaddleRange)
            {
                var hit = (ball.X - _paddleX) / (PaddleWidth / 2);
                var maxSpeed = 570 * DifficultySpeed * (1 + .1 * (_level - 1));
                var speed = Math.Min(maxSpeed, Math.Sqrt(ball.Vx * ball.Vx + ball.Vy * ball.Vy) * 1.025);
                ball.Vx = hit * speed * .88;
                ball.Vy = -Math.Sqrt(Math.Max(12000, speed * speed - ball.Vx * ball.Vx));
                ball.Y = PaddleCollisionTop - BallRadius - 1;
                var catchFrameCount = Math.Max(_currentCharacter.CatchLeftFrames.Length, _currentCharacter.CatchRightFrames.Length);
                _catchAnimationRemaining = Math.Max(.42, catchFrameCount / 24d); _characterFrameElapsed = 0; _characterFrameIndex = 0; PlayCatchSound();
            }

            foreach (var b in _bricks.Where(b => b.Alive))
            {
                var cx = Math.Clamp(ball.X, b.X, b.X + b.Width); var cy = Math.Clamp(ball.Y, b.Y, b.Y + b.Height);
                var dx = ball.X - cx; var dy = ball.Y - cy;
                if (dx * dx + dy * dy >= BallRadius * BallRadius) continue;
                if (Math.Abs(dx) > Math.Abs(dy)) ball.Vx *= -1; else ball.Vy *= -1;
                b.HitPoints--; b.Card.Opacity = b.HitPoints > 0 ? .62 : 0;
                _score += b.HitPoints > 0 ? 25 : 100; ScoreText.Text = _score.ToString("D4");
                if (b.HitPoints == 0) { b.Alive = false; GameLayer.Children.Remove(b.Card); RemainingText.Text = _bricks.Count(x => x.Alive).ToString(); }
                if (!_bricks.Any(x => x.Alive)) { AdvanceLevel(); return true; }
                break;
            }

            if (ball.Y > H + 18) ball.Dead = true;
            else Place(ball.View, ball.X - 16, ball.Y - 16);
        }

        foreach (var ball in _balls.Where(b => b.Dead).ToList())
        {
            if (ReferenceEquals(ball.View, _ballView)) ball.View.Visibility = Visibility.Collapsed;
            else GameLayer.Children.Remove(ball.View);
            _balls.Remove(ball);
        }

        if (_balls.Count > 0) return false;
        // 这一轮的小球全部漏掉才扣一条命
        ClearBoost(); _lives--; LivesText.Text = _lives > 0 ? string.Join(" ", Enumerable.Repeat("♥", _lives)) : "—";
        if (_lives <= 0) { Finish(false); return true; }
        _state = GameState.Serve; _vx = 0; _vy = 0; _assistRemaining = 0;
        if (_ballView is not null) _ballView.Visibility = Visibility.Visible;
        PlaceBallOnPaddle(); ServeHint.Visibility = Visibility.Visible;
        return true;
    }

    /// <summary>外挂：把球的横向速度往最近的活砖块上带，保证能砸到砖。</summary>
    private void SteerTowardBrick(Ball ball, double dt)
    {
        Brick? best = null; var bestDistance = double.MaxValue;
        foreach (var b in _bricks)
        {
            if (!b.Alive) continue;
            var dx = b.X + b.Width / 2 - ball.X; var dy = b.Y + b.Height / 2 - ball.Y;
            var distance = dx * dx + dy * dy;
            if (distance >= bestDistance) continue;
            bestDistance = distance; best = b;
        }
        if (best is null) return;
        var offset = best.X + best.Width / 2 - ball.X;
        var desired = Math.Sign(offset) * Math.Clamp(Math.Abs(ball.Vx) + 300, 260, 430);
        ball.Vx += Math.Clamp(desired - ball.Vx, -1100 * dt, 1100 * dt);
    }

    private void UpdateAssistTimer(double dt)
    {
        if (_assistRemaining > 0)
        {
            _assistRemaining = Math.Max(0, _assistRemaining - dt);
            AssistText.Text = $"外挂 {_assistRemaining:0.0}s";
            AssistText.Visibility = Visibility.Visible;
        }
        if (_assistCooldown > 0)
        {
            _assistCooldown = Math.Max(0, _assistCooldown - dt);
            if (_assistRemaining <= 0)
            {
                AssistText.Text = $"外挂冷却 {_assistCooldown:0.0}s";
                AssistText.Visibility = Visibility.Visible;
            }
        }
        else if (_assistRemaining <= 0) AssistText.Visibility = Visibility.Collapsed;
    }

    private void ActivateAssist()
    {
        if (_state != GameState.Playing) return;
        if (_assistRemaining > 0 || _assistCooldown > 0) return;
        _assistRemaining = AssistDuration; _assistCooldown = AssistCooldown;
        AssistText.Text = $"外挂 {_assistRemaining:0.0}s"; AssistText.Visibility = Visibility.Visible;
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        ActivateAssist(); e.Handled = true;
    }

    private void Assist_Click(object sender, RoutedEventArgs e)
    {
        ActivateAssist();
    }

    private bool _updateBusy;

    /// <summary>设置面板里的版本文字 + 检查更新。发现新版本会走「下载 → 替换 → 重启」的全自动流程。</summary>
    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updateBusy) return;
        if (!UpdateService.IsConfigured)
        {
            SetUpdateStatus("未配置更新源：把 UpdateService.cs 顶部的 owner 改成你的 GitHub 用户名", false);
            return;
        }
        _updateBusy = true; UpdateButton.IsEnabled = false;
        SetUpdateStatus("正在检查更新…");
        try
        {
            var info = await UpdateService.CheckAsync();
            if (info is null) { SetUpdateStatus($"已是最新版本 {UpdateService.CurrentVersionText}"); return; }
            SetUpdateStatus($"发现新版本 v{info.Version}");
            var answer = MessageBox.Show(this,
                $"发现新版本 v{info.Version}（当前 {UpdateService.CurrentVersionText}）。\n\n是否立即下载并更新？更新完成后游戏会自动重启。",
                "检查更新", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) { SetUpdateStatus($"已发现 v{info.Version}，本次已取消"); return; }
            var progress = new Progress<double>(percent => SetUpdateStatus($"正在下载更新包 {percent:0}%"));
            var staged = await UpdateService.DownloadAndStageAsync(info, progress);
            SetUpdateStatus("更新包已就绪，正在重启完成更新…");
            UpdateService.LaunchUpdater(staged);
            Close();
        }
        catch (Exception ex)
        {
            SetUpdateStatus("更新失败：" + ex.Message, false);
        }
        finally
        {
            _updateBusy = false; UpdateButton.IsEnabled = true;
        }
    }

    private void SetUpdateStatus(string text, bool ok = true)
    {
        UpdateStatus.Text = text;
        UpdateStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        UpdateStatus.Foreground = new SolidColorBrush(ok ? Color.FromRgb(0x83, 0xF0, 0xCB) : Color.FromRgb(0xFF, 0xB4, 0x9E));
    }

    /// <summary>启动后静默查一次，有新版本只在设置面板里提示，不打断游戏。</summary>
    private void StartSilentUpdateCheck()
    {
        if (!UpdateService.IsConfigured) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            try
            {
                var info = await UpdateService.CheckAsync();
                if (info is not null) SetUpdateStatus($"发现新版本 v{info.Version} · 点「检查更新」一键升级");
            }
            catch { /* 离线或仓库未配置时静默忽略 */ }
        };
        timer.Start();
    }

    private void AnimateIconGather(double dt)
    {
        _gatherElapsed += dt;
        var ballProgress = Math.Clamp(_gatherElapsed / GatherDuration, 0, 1);
        var ballEased = 1 - Math.Pow(1 - ballProgress, 3);
        _ballX = _ballStartX + (_paddleX - _ballStartX) * ballEased;
        var targetBallY = _paddleY - BallRadius - 3;
        _ballY = _ballStartY + (targetBallY - _ballStartY) * ballEased;
        Place(_ballView, _ballX - 16, _ballY - 16);
        for (var i = 0; i < _bricks.Count; i++)
        {
            var brick = _bricks[i];
            var progress = Math.Clamp((_gatherElapsed - i * GatherStagger) / GatherDuration, 0, 1);
            var eased = 1 - Math.Pow(1 - progress, 3);
            var x = brick.StartX + (brick.TargetX - brick.StartX) * eased;
            var y = brick.StartY + (brick.TargetY - brick.StartY) * eased;
            brick.Card.Width = brick.StartWidth + (brick.TargetWidth - brick.StartWidth) * eased;
            brick.Card.Height = brick.StartHeight + (brick.TargetHeight - brick.StartHeight) * eased;
            Place(brick.Card, x, y);
            if (progress >= 1) { brick.X = brick.TargetX; brick.Y = brick.TargetY; brick.Width = brick.TargetWidth; brick.Height = brick.TargetHeight; }
        }
        if (_gatherElapsed >= GatherDuration + Math.Max(0, _bricks.Count - 1) * GatherStagger)
        {
            // 砖墙摆好后球先停在角色手里，玩家可自由移动角色决定发球位置，点击或空格才发球
            _iconsGathered = true; _state = GameState.Serve;
            if (_paddleView is not null) _paddleView.Visibility = Visibility.Visible;
            if (_ballView is not null) _ballView.Visibility = Visibility.Visible;
            _vx = 0; _vy = 0;
            PlaceBallOnPaddle(); UpdateStats();
            ServeHint.Visibility = Visibility.Visible;
        }
    }

    private void Finish(bool won)
    {
        _state = won ? GameState.Won : GameState.Lost; _timer.Stop(); ClearBoost(); ClearBalls();
        _assistRemaining = 0; _assistCooldown = 0; AssistText.Visibility = Visibility.Collapsed;
        ShowOverlay(won ? "桌面清爽！" : "小球跑掉了", won ? $"清空图标，最终得分 {_score}。" : $"最终得分 {_score}。真实文件没有受到影响。", "再玩一次");
    }
    private void AdvanceLevel()
    { if (_level >= MaximumLevel) { Finish(true); return; }
        _level++;
        LevelText.Text = _level.ToString();
        _score += 500; ScoreText.Text = _score.ToString("D4");
        _vx *= 1.1; _vy *= 1.1;
        _bricks.Clear();
        var paths = _stagePaths.Where(path => !string.Equals(path, _ballPath, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (paths.Count == 0) { Finish(true); return; }
        var columns = Math.Clamp((int)Math.Round(W / 145), 10, 18);
        const double gapX = 12, gapY = 12, brickHeight = 68, top = 96;
        var brickWidth = Math.Clamp((W - 160 - gapX * (columns - 1)) / columns, 72, 104);
        var gridWidth = columns * brickWidth + (columns - 1) * gapX;
        var startX = (W - gridWidth) / 2;
        _currentLayout = ChooseRandomLayout();
        for (var i = 0; i < paths.Count; i++)
        {
            var point = GetLayoutPosition(i, columns, brickWidth, brickHeight, gapX, gapY, startX, top, _currentLayout);
            var x = point.X; var y = point.Y;
            var hp = GetBrickHitPoints(i);
            var card = BuildBrick(paths[i], brickWidth, brickHeight, i);
            Canvas.SetLeft(card, x); Canvas.SetTop(card, y); GameLayer.Children.Add(card);
            _bricks.Add(new Brick(paths[i], x, y, brickWidth, brickHeight, hp, card, i));
        }
        _iconsGathered = true; _state = GameState.Serve; _timer.Stop(); _assistRemaining = 0;
        ClearBalls();
        PlaceBallOnPaddle(); UpdateStats();
        ShowOverlay($"第 {_level} 关", $"随机布局：{LayoutNames[_currentLayout]}。可直接更换接球角色或球图标，点击继续后立即生效。", "应用并进入下一关");
    }

    private void UpdateStats() { ScoreText.Text = _score.ToString("D4"); RemainingText.Text = _bricks.Count(x => x.Alive).ToString(); }
    private void DrawParticles() { /* Kept as a separate rendering hook for future hit effects. */ }

    private enum GameState { Ready, Gathering, Playing, Paused, Serve, Won, Lost }
    private enum CharacterMotionState { Idle, Move, Catch }
    private sealed record IconChoice(string Name, string? Path);
    private sealed record CharacterDefinition(string Name, string Folder, string[] IdleFrames, string[] MoveLeftFrames, string[] MoveRightFrames, string[] CatchLeftFrames, string[] CatchRightFrames, bool MirrorOnLeft, string? CatchSound = null);
    private sealed class Brick(string path, double x, double y, double width, double height, int hp, Border card, int index)
    { public string Path { get; set; } = path; public double X { get; set; } = x; public double Y { get; set; } = y; public double Width { get; set; } = width; public double Height { get; set; } = height; public double StartX { get; set; } = x; public double StartY { get; set; } = y; public double StartWidth { get; set; } = width; public double StartHeight { get; set; } = height; public double TargetX { get; set; } = x; public double TargetY { get; set; } = y; public double TargetWidth { get; set; } = width; public double TargetHeight { get; set; } = height; public int HitPoints { get; set; } = hp; public Border Card { get; } = card; public int Index { get; } = index; public bool Alive { get; set; } = true; }
    private sealed record Particle(double X, double Y, double Vx, double Vy, double Life);
    private sealed class Ball(double x, double y, double vx, double vy, Image view)
    { public double X { get; set; } = x; public double Y { get; set; } = y; public double Vx { get; set; } = vx; public double Vy { get; set; } = vy; public Image View { get; } = view; public bool Dead { get; set; } }
    private static bool PathExists(string path) => System.IO.File.Exists(path) || Directory.Exists(path);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo { public IntPtr hIcon; public int iIcon; public uint dwAttributes; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string? szDisplayName; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string? szTypeName; }
    private const uint ShgfiIcon = 0x00000100, ShgfiLargeIcon = 0x00000000, ShgfiDisplayName = 0x00000200;
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfo(string path, uint fileAttributes, ref ShFileInfo info, uint size, uint flags);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(IntPtr handle);
    private const uint SwpNoActivate = 0x0010;
    private const int SwMinimize = 6;
    [StructLayout(LayoutKind.Sequential)] private struct PointInt { public int X; public int Y; }
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ClientToScreen(IntPtr hwnd, ref PointInt point);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("kernel32.dll")] private static extern IntPtr GetConsoleWindow();
}
