using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.IO;
using Microsoft.Win32;

namespace GuguToolbox
{
    public partial class MainWindow : Window
    {
        // Windows API imports for sending input to other applications
        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int SW_RESTORE = 9;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const byte VK_TILDE = 0xC0;  // ~ 键（波浪号键）
        private const byte VK_RETURN = 0x0D;

        // 鼠标事件常量
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;

        // 全局热键相关常量
        private const int HOTKEY_ID_F10 = 9000;
        private const int HOTKEY_ID_F8 = 9001;
        private const int HOTKEY_ID_F7 = 9002;
        private const uint MOD_NONE = 0x0000;
        private const uint VK_F7 = 0x76;
        private const uint VK_F8 = 0x77;
        private const uint VK_F10 = 0x79;
        private const int WM_HOTKEY = 0x0312;
        private IntPtr _windowHandle;

        // 连点器相关变量（高精度后台线程 + Stopwatch）
        private CancellationTokenSource _clickCts;
        private Thread _clickThread;
        private double _clickIntervalSeconds = 0.1;
        private bool _isClicking = false;
        private byte _currentKey = 0x41; // 默认 'A' 键
        
        // 长按功能相关变量
        private bool _isHolding = false;
        private bool _holdingIsKeyboard = true;
        private byte _holdingKey = 0x41;
        private int _holdingMouseIndex = 0;

        // 汉化补丁相关变量
        private string _gamePath = "";
        private string _selectedPatchFile = "";
        private PatchPackageAnalysis _selectedPatchAnalysis;
        
        // 地图标记相关变量
        private string _configFilePath = "";

        private readonly string _settingsPath;

        public MainWindow() : this(ToolboxSettings.DefaultSettingsPath) { }

        internal MainWindow(string settingsPath)
        {
            _settingsPath = settingsPath;
            InitializeComponent();
            InitializeEnvironment();
            
            // 注册单选按钮事件
            rbKeyboard.Checked += RbKeyboard_Checked;
            rbMouse.Checked += RbMouse_Checked;
            cmbMouseButton.SelectionChanged += (s, e) => UpdateIntervalStatusText(_clickIntervalSeconds);
            
            // 注册全局热键
            this.Loaded += MainWindow_Loaded;
            this.Closed += MainWindow_Closed;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            PlayWindowEntrance();

            // 恢复上次保存的本地配置
            LoadUserSettings();
            InitializePatches();

            // 获取窗口句柄
            var helper = new WindowInteropHelper(this);
            _windowHandle = helper.Handle;
            
            // 初始化预设库
            InitializePresetLibrary();
            
            // 注册全局热键
            bool f7Success = RegisterHotKey(_windowHandle, HOTKEY_ID_F7, MOD_NONE, VK_F7);
            bool f8Success = RegisterHotKey(_windowHandle, HOTKEY_ID_F8, MOD_NONE, VK_F8);
            bool f10Success = RegisterHotKey(_windowHandle, HOTKEY_ID_F10, MOD_NONE, VK_F10);
            
            if (!f7Success || !f8Success || !f10Success)
            {
                string failedKeys = "";
                if (!f7Success) failedKeys += "F7 ";
                if (!f8Success) failedKeys += "F8 ";
                if (!f10Success) failedKeys += "F10 ";
                MessageBox.Show($"注册快捷键 {failedKeys}失败，可能已被其他程序占用。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            
            // 添加消息钩子
            HwndSource source = HwndSource.FromHwnd(_windowHandle);
            source.AddHook(HwndHook);
        }

        private void MainWindow_Closed(object sender, EventArgs e)
        {
            // 保存本地配置
            SaveUserSettings();

            // 停止连点器
            if (_isClicking)
            {
                StopClickingWorker();
                _isClicking = false;
            }
            
            // 停止长按（释放快照按键，避免切换后卡键）
            if (_isHolding)
            {
                ReleaseHeldInput();
                _isHolding = false;
            }
            
            // 取消注册热键
            if (_windowHandle != IntPtr.Zero)
            {
                UnregisterHotKey(_windowHandle, HOTKEY_ID_F7);
                UnregisterHotKey(_windowHandle, HOTKEY_ID_F8);
                UnregisterHotKey(_windowHandle, HOTKEY_ID_F10);
            }
            
            // 确保程序完全退出
            Application.Current.Shutdown();
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int hotkeyId = wParam.ToInt32();
                
                if (hotkeyId == HOTKEY_ID_F7)
                {
                    // F7 - 启动/停止长按
                    ToggleHolding();
                    handled = true;
                }
                else if (hotkeyId == HOTKEY_ID_F8)
                {
                    // F8 - 启动/暂停连点
                    ToggleClicking();
                    handled = true;
                }
                else if (hotkeyId == HOTKEY_ID_F10)
                {
                    // F10 - 切换显示/隐藏窗口
                    if (this.Visibility == Visibility.Visible && this.WindowState != WindowState.Minimized)
                    {
                        // 窗口当前可见且未最小化，则隐藏窗口
                        this.Hide();
                    }
                    else
                    {
                        // 窗口当前隐藏或最小化，则显示并激活窗口
                        this.Show();
                        this.Activate();
                        this.WindowState = WindowState.Normal;
                    }
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private bool MotionEnabled => SystemParameters.ClientAreaAnimation;

        private void PlayWindowEntrance()
        {
            Shell.Opacity = 1;
            ShellTranslate.Y = 0;
            if (!MotionEnabled)
            {
                return;
            }

            Shell.Opacity = 0;
            Storyboard storyboard = ((Storyboard)FindResource("WindowEntranceStoryboard")).Clone();
            storyboard.Begin(this);
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || e.Source != MainTabs || !(MainTabs.SelectedContent is FrameworkElement content))
            {
                return;
            }

            if (MainTabs.SelectedItem is TabItem selectedTab)
            {
                selectedTab.Focus();
            }

            TranslateTransform translate = content.RenderTransform as TranslateTransform;
            if (translate == null)
            {
                translate = new TranslateTransform();
                content.RenderTransform = translate;
            }

            content.Opacity = 1;
            translate.Y = 0;
            if (!MotionEnabled)
            {
                return;
            }

            content.Opacity = 0;
            translate.Y = 8;
            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
            content.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = easing
            });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = easing
            });
        }

        private static Task<uint> CopyCommandsAsync(string commands, IntPtr target)
        {
            return ClipboardAccess.RetryAsync(() =>
            {
                if (target != IntPtr.Zero && GetForegroundWindow() != target) return 0u;
                // Disable the synchronous WinForms retries. ClipboardAccess waits asynchronously.
                var data = new System.Windows.Forms.DataObject(System.Windows.Forms.DataFormats.UnicodeText, commands);
                System.Windows.Forms.Clipboard.SetDataObject(data, true, 0, 0);
                return GetClipboardSequenceNumber();
            });
        }

        private async Task<bool> SendCommandsToArkAsync(string commands)
        {
            IntPtr arkWindow = FindArkWindow();
            if (arkWindow == IntPtr.Zero) return false;

            ShowWindow(arkWindow, SW_RESTORE);
            SetForegroundWindow(arkWindow);
            await Task.Delay(200);
            if (GetForegroundWindow() != arkWindow) return false;

            // Copy before opening the console so a busy clipboard leaves the game untouched.
            uint sequence = await CopyCommandsAsync(commands, arkWindow);
            if (sequence == 0 || GetForegroundWindow() != arkWindow) return false;
            await SendKeyAsync(VK_TILDE);
            await Task.Delay(150);

            // Never submit another application's clipboard contents if the user copies mid-send.
            bool ready = await ClipboardAccess.RetryAsync(() =>
                GetForegroundWindow() == arkWindow && GetClipboardSequenceNumber() == sequence &&
                Clipboard.GetText() == commands);
            if (!ready || GetClipboardSequenceNumber() != sequence || GetForegroundWindow() != arkWindow) return false;
            try { System.Windows.Forms.SendKeys.SendWait("^v"); }
            catch (ExternalException ex)
            {
                throw new InvalidOperationException("无法发送 Ctrl+V，指令已复制，请在游戏控制台手动粘贴。", ex);
            }
            await Task.Delay(150);
            if (GetClipboardSequenceNumber() != sequence || GetForegroundWindow() != arkWindow) return false;
            await SendKeyAsync(VK_RETURN);
            return true;
        }

        private IntPtr FindArkWindow()
        {
            // A matching window title alone can also belong to a browser or chat.
            foreach (string name in new[] { "ArkAscended", "ShooterGame" })
            {
                var processes = Process.GetProcessesByName(name);
                try
                {
                    foreach (var process in processes)
                    {
                        var handle = process.MainWindowHandle;
                        if (handle != IntPtr.Zero) return handle;
                    }
                }
                finally
                {
                    foreach (var process in processes) process.Dispose();
                }
            }
            return IntPtr.Zero;
        }

        private async Task SendKeyAsync(byte keyCode)
        {
            keybd_event(keyCode, 0, 0, UIntPtr.Zero);
            await Task.Delay(50);
            keybd_event(keyCode, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        // ===== 连点器功能实现 =====

        private void RbKeyboard_Checked(object sender, RoutedEventArgs e)
        {
            pnlKeyboard.Visibility = Visibility.Visible;
            pnlMouse.Visibility = Visibility.Collapsed;
            UpdateIntervalStatusText(_clickIntervalSeconds);
        }

        private void RbMouse_Checked(object sender, RoutedEventArgs e)
        {
            pnlKeyboard.Visibility = Visibility.Collapsed;
            pnlMouse.Visibility = Visibility.Visible;
            UpdateIntervalStatusText(_clickIntervalSeconds);
        }

        private void TxtKey_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            e.Handled = true;
            
            // 获取按下的键
            Key key = e.Key;
            if (key == Key.System)
                key = e.SystemKey;
            
            // 转换为虚拟键码
            _currentKey = (byte)KeyInterop.VirtualKeyFromKey(key);
            
            // 显示按键名称
            txtKey.Text = key.ToString();
            UpdateIntervalStatusText(_clickIntervalSeconds);
        }

        private void BtnToggle_Click(object sender, RoutedEventArgs e)
        {
            ToggleClicking();
        }
        
        private void BtnHold_Click(object sender, RoutedEventArgs e)
        {
            ToggleHolding();
        }
        
        private void ReleaseHeldInput()
        {
            if (_holdingIsKeyboard)
            {
                keybd_event(_holdingKey, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
            else
            {
                SimulateMouseUp(_holdingMouseIndex);
            }
        }

        private void UpdateInputLockState()
        {
            bool unlocked = !_isHolding && !_isClicking;
            rbKeyboard.IsEnabled = unlocked;
            rbMouse.IsEnabled = unlocked;
            txtKey.IsEnabled = unlocked;
            cmbMouseButton.IsEnabled = unlocked;
            UpdateIntervalStatusText(_clickIntervalSeconds);
        }

        private void ToggleHolding()
        {
            _isHolding = !_isHolding;
            
            if (_isHolding)
            {
                // 快照当前模式与按键，防止运行期间切换导致抬起事件丢失
                _holdingIsKeyboard = rbKeyboard.IsChecked == true;
                _holdingKey = _currentKey;
                _holdingMouseIndex = cmbMouseButton.SelectedIndex;

                // 开始长按
                if (_holdingIsKeyboard)
                {
                    keybd_event(_holdingKey, 0, 0, UIntPtr.Zero);
                }
                else
                {
                    SimulateMouseDown(_holdingMouseIndex);
                }
                
                btnHold.Content = "停止长按 (F7)";
                btnHold.SetResourceReference(StyleProperty, "ArkStopButton");
            }
            else
            {
                // 停止长按（释放快照按键）
                ReleaseHeldInput();
                
                btnHold.Content = "启动长按 (F7)";
                btnHold.SetResourceReference(StyleProperty, "ArkSecondaryButton");
            }

            UpdateInputLockState();
        }

        private void LoadUserSettings()
        {
            ToolboxSettings settings = ToolboxSettings.Load(_settingsPath);
            ApplyTheme(settings.DarkTheme);

            chkRemoveSomeLight.IsChecked = settings.RemoveSomeLight;
            chkRemoveWaterSurface.IsChecked = settings.RemoveWaterSurface;
            chkRemoveUnderwater.IsChecked = settings.RemoveUnderwater;
            chkRemoveVolumetricCloud.IsChecked = settings.RemoveVolumetricCloud;
            chkRemoveWaterReflection.IsChecked = settings.RemoveWaterReflection;
            chkCloseSomeTreeLight.IsChecked = settings.CloseSomeTreeLight;
            chkRemoveGroundGrass.IsChecked = settings.RemoveGroundGrass;
            chkRemoveFog.IsChecked = settings.RemoveFog;
            UpdateSelection();

            _currentKey = settings.KeyCode;
            txtKey.Text = string.IsNullOrWhiteSpace(settings.KeyName) ? "A" : settings.KeyName;
            cmbMouseButton.SelectedIndex = settings.MouseButtonIndex;
            rbKeyboard.IsChecked = settings.IsKeyboardMode;
            rbMouse.IsChecked = !settings.IsKeyboardMode;

            _clickIntervalSeconds = settings.ClickIntervalSeconds;
            txtCustomInterval.Text = _clickIntervalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            UpdateIntervalStatusText(_clickIntervalSeconds);

            if (!string.IsNullOrWhiteSpace(settings.CustomPresetFolder) && Directory.Exists(settings.CustomPresetFolder))
            {
                _customPresetFolder = settings.CustomPresetFolder;
            }

            if (!string.IsNullOrWhiteSpace(settings.GamePath) && ValidateArkGamePath(settings.GamePath))
            {
                _gamePath = settings.GamePath;
                txtGamePath.Text = _gamePath;
                txtGamePath.SetResourceReference(TextBlock.ForegroundProperty, "ArkTextPrimaryBrush");
            }

            if (!string.IsNullOrWhiteSpace(settings.ConfigFilePath) && File.Exists(settings.ConfigFilePath))
            {
                LoadMarkerConfig(settings.ConfigFilePath);
            }
        }

        private bool SaveUserSettings()
        {
            try
            {
                var settings = new ToolboxSettings
                {
                    DarkTheme = _darkTheme,
                    GamePath = _gamePath ?? "",
                    ConfigFilePath = _configFilePath ?? "",
                    CustomPresetFolder = _customPresetFolder ?? "",
                    IsKeyboardMode = rbKeyboard.IsChecked == true,
                    KeyCode = _currentKey,
                    KeyName = string.IsNullOrWhiteSpace(txtKey.Text) ? "A" : txtKey.Text.Trim(),
                    MouseButtonIndex = Math.Max(0, cmbMouseButton.SelectedIndex),
                    ClickIntervalSeconds = _clickIntervalSeconds,
                    RemoveSomeLight = chkRemoveSomeLight.IsChecked == true,
                    RemoveWaterSurface = chkRemoveWaterSurface.IsChecked == true,
                    RemoveUnderwater = chkRemoveUnderwater.IsChecked == true,
                    RemoveVolumetricCloud = chkRemoveVolumetricCloud.IsChecked == true,
                    RemoveWaterReflection = chkRemoveWaterReflection.IsChecked == true,
                    CloseSomeTreeLight = chkCloseSomeTreeLight.IsChecked == true,
                    RemoveGroundGrass = chkRemoveGroundGrass.IsChecked == true,
                    RemoveFog = chkRemoveFog.IsChecked == true
                };
                settings.Save(_settingsPath);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void UpdateIntervalStatusText(double seconds)
        {
            intervalOne.IsChecked = seconds == 1;
            intervalHalf.IsChecked = seconds == 0.5;
            intervalFast.IsChecked = seconds == 0.1;
            intervalTurbo.IsChecked = seconds == 0.01;
            var state = _isHolding && _isClicking ? "长按和连点中" :
                _isClicking ? "连点中" : _isHolding ? "长按中" : "待机";
            string key = rbKeyboard.IsChecked == true ? txtKey.Text :
                "鼠标" + (cmbMouseButton.SelectedItem as ComboBoxItem)?.Content;
            string rate = seconds <= 1 ? $"每秒 {1.0 / seconds:0.##} 次" : $"每 {seconds:0.###} 秒 1 次";
            txtIntervalStatus.Text = $"{state}  ·  {key}  ·  {rate}";
        }

        private void ToggleClicking()
        {
            _isClicking = !_isClicking;
            
            if (_isClicking)
            {
                bool isKeyboard = rbKeyboard.IsChecked == true;
                byte keyCode = _currentKey;
                int mouseIndex = cmbMouseButton.SelectedIndex;
                StartClickingWorker(isKeyboard, keyCode, mouseIndex, _clickIntervalSeconds);
                btnToggle.Content = "暂停连点 (F8)";
                btnToggle.SetResourceReference(StyleProperty, "ArkStopButton");
            }
            else
            {
                StopClickingWorker();
                btnToggle.Content = "启动连点 (F8)";
                btnToggle.SetResourceReference(StyleProperty, "ArkPrimaryButton");
            }

            UpdateInputLockState();
        }

        private void StartClickingWorker(bool isKeyboard, byte keyCode, int mouseIndex, double intervalSeconds)
        {
            StopClickingWorker();
            _clickCts = new CancellationTokenSource();
            CancellationToken token = _clickCts.Token;
            long intervalTicks = Math.Max(1L, (long)Math.Round(intervalSeconds * Stopwatch.Frequency));

            _clickThread = new Thread(() =>
            {
                Stopwatch sw = Stopwatch.StartNew();
                long nextTick = 0;

                while (!token.IsCancellationRequested)
                {
                    if (isKeyboard)
                    {
                        SimulateKeyPress(keyCode);
                    }
                    else
                    {
                        SimulateMouseClick(mouseIndex);
                    }

                    nextTick += intervalTicks;
                    while (!token.IsCancellationRequested)
                    {
                        long remainingTicks = nextTick - sw.ElapsedTicks;
                        if (remainingTicks <= 0)
                        {
                            break;
                        }

                        double remainingMs = remainingTicks * 1000.0 / Stopwatch.Frequency;
                        if (remainingMs > 16.0)
                        {
                            if (token.WaitHandle.WaitOne((int)(remainingMs - 14.0)))
                            {
                                break;
                            }
                        }
                        else
                        {
                            Thread.SpinWait(20);
                        }
                    }
                }
            })
            {
                IsBackground = true,
                Name = "GuguAutoClicker"
            };
            _clickThread.Start();
        }

        private void StopClickingWorker()
        {
            if (_clickCts != null)
            {
                try
                {
                    _clickCts.Cancel();
                }
                catch { }
            }

            if (_clickThread != null && _clickThread.IsAlive)
            {
                _clickThread.Join(300);
            }

            if (_clickCts != null)
            {
                _clickCts.Dispose();
                _clickCts = null;
            }
            _clickThread = null;
        }

        private void SimulateKeyPress(byte keyCode)
        {
            keybd_event(keyCode, 0, 0, UIntPtr.Zero);
            keybd_event(keyCode, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        private void SimulateMouseClick(int buttonIndex)
        {
            switch (buttonIndex)
            {
                case 0: // 左键
                    mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                    mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                    break;
                case 1: // 右键
                    mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, UIntPtr.Zero);
                    mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, UIntPtr.Zero);
                    break;
                case 2: // 中键
                    mouse_event(MOUSEEVENTF_MIDDLEDOWN, 0, 0, 0, UIntPtr.Zero);
                    mouse_event(MOUSEEVENTF_MIDDLEUP, 0, 0, 0, UIntPtr.Zero);
                    break;
            }
        }
        
        private void SimulateMouseDown(int buttonIndex)
        {
            switch (buttonIndex)
            {
                case 0: // 左键
                    mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                    break;
                case 1: // 右键
                    mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, UIntPtr.Zero);
                    break;
                case 2: // 中键
                    mouse_event(MOUSEEVENTF_MIDDLEDOWN, 0, 0, 0, UIntPtr.Zero);
                    break;
            }
        }
        
        private void SimulateMouseUp(int buttonIndex)
        {
            switch (buttonIndex)
            {
                case 0: // 左键
                    mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                    break;
                case 1: // 右键
                    mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, UIntPtr.Zero);
                    break;
                case 2: // 中键
                    mouse_event(MOUSEEVENTF_MIDDLEUP, 0, 0, 0, UIntPtr.Zero);
                    break;
            }
        }

        private int _testClicks;

        private void BtnTest_Click(object sender, RoutedEventArgs e)
        {
            testCount.Text = (++_testClicks).ToString();
        }

        private void ResetTest_Click(object sender, RoutedEventArgs e)
        {
            _testClicks = 0;
            testCount.Text = "0";
            txtTest.Clear();
        }

        private void Interval_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            BtnSetCustom_Click(sender, e);
        }

        private void BtnSetCustom_Click(object sender, RoutedEventArgs e)
        {
            double value;
            var format = System.Globalization.NumberStyles.AllowDecimalPoint;
            string input = txtCustomInterval.Text.Trim();
            if ((!double.TryParse(input, format, System.Globalization.CultureInfo.InvariantCulture, out value) &&
                 !double.TryParse(input, format, System.Globalization.CultureInfo.CurrentCulture, out value)) ||
                !(value >= 0.01 && value <= 100))
            {
                intervalError.Text = "请输入 0.01 至 100 秒之间的数值。";
                return;
            }
            SetClickInterval(value);
        }

        private void Interval_Click(object sender, RoutedEventArgs e)
        {
            SetClickInterval(sender == intervalOne ? 1 : sender == intervalHalf ? 0.5 : sender == intervalFast ? 0.1 : 0.01);
        }

        private void SetClickInterval(double seconds)
        {
            intervalError.Text = "";
            _clickIntervalSeconds = seconds;
            txtCustomInterval.Text = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            UpdateIntervalStatusText(seconds);
            if (_isClicking)
                StartClickingWorker(rbKeyboard.IsChecked == true, _currentKey, cmbMouseButton.SelectedIndex, seconds);
        }

        private void DropZone_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Space && e.Key != Key.Enter) return;
            e.Handled = true;
            DropZone_Click(sender, null);
        }

        // ===== 汉化补丁安装功能实现 =====

        private void SelectGamePath_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "请选择ARK游戏安装目录",
                ShowNewFolderButton = false
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string selectedPath = dialog.SelectedPath;
                
                // 验证是否是有效的ARK游戏目录
                if (ValidateArkGamePath(selectedPath))
                {
                    ClearLocalSelection();
                    _gamePath = selectedPath;
                    txtGamePath.Text = selectedPath;
                    txtGamePath.SetResourceReference(TextBlock.ForegroundProperty, "ArkTextPrimaryBrush");
                    ReloadPatches();
                }
                else
                {
                    MessageBox.Show("所选目录不是有效的ARK游戏目录！\n\n请确保目录中包含 ShooterGame 文件夹。", 
                        "路径错误", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void DropZone_Click(object sender, MouseButtonEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择汉化补丁压缩包",
                Filter = "ZIP压缩包|*.zip",
                Multiselect = false
            };

            if (dialog.ShowDialog() == true)
            {
                string selectedFile = dialog.FileName;
                ProcessPatchFile(selectedFile);
            }
        }

        private void BtnDetectPath_Click(object sender, RoutedEventArgs e)
        {
            ClearLocalSelection();
            txtPatchMessage.Text = "正在检测游戏路径…";
            string detectedPath = DetectArkGamePath();
            
            if (!string.IsNullOrEmpty(detectedPath))
            {
                _gamePath = detectedPath;
                txtGamePath.Text = detectedPath;
                txtGamePath.SetResourceReference(TextBlock.ForegroundProperty, "ArkTextPrimaryBrush");
            }
            else
            {
                _gamePath = "";
                txtGamePath.Text = "未检测到游戏路径";

            }
            ReloadPatches();
        }


        private void DropZone_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files.Length > 0)
                {
                    ProcessPatchFile(files[0]);
                }
            }

        }

        private void DropZone_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                AnimateDropZone(true);
            }
        }

        private void DropZone_DragLeave(object sender, DragEventArgs e)
        {
            AnimateDropZone(false);
        }

        private void AnimateDropZone(bool isActive, bool accepted = false)
        {
            string borderKey = isActive ? "ArkAccentBrush" : accepted ? "ArkTextPrimaryBrush" : "ArkBorderStrongBrush";
            dropZone.SetResourceReference(Border.BorderBrushProperty, borderKey);
            dropZone.SetResourceReference(Border.BackgroundProperty, isActive ? "ArkSurfaceHoverBrush" : "ArkSurfaceRaisedBrush");
            txtDropHint.SetResourceReference(TextBlock.ForegroundProperty, isActive || accepted ? "ArkTextPrimaryBrush" : "ArkTextSecondaryBrush");

            ScaleTransform scale = dropZone.RenderTransform as ScaleTransform;
            if (scale == null)
            {
                scale = new ScaleTransform(1, 1);
                dropZone.RenderTransform = scale;
            }

            double target = isActive ? 1.012 : 1;
            if (!MotionEnabled)
            {
                scale.ScaleX = target;
                scale.ScaleY = target;
                return;
            }

            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
            var xAnimation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(160)) { EasingFunction = easing };
            var yAnimation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(160)) { EasingFunction = easing };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, xAnimation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, yAnimation);
        }

        private async void BtnInstall_Click(object sender, RoutedEventArgs e)
        {
            if (_patchBusy || _patchConflict) return;
            if (string.IsNullOrEmpty(_gamePath))
            {
                MessageBox.Show("请先检测或选择游戏路径！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrEmpty(_selectedPatchFile))
            {
                MessageBox.Show("请先选择补丁文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                SetPatchBusy(true);
                PatchLibrary.RequireGameClosed();
                var package = await Task.Run(() => PatchCatalog.MatchLocalZip(_selectedPatchFile, _known));
                if (package == null)
                {
                    if (_selectedPatchAnalysis.HasTranslationGroup && _installed != null)
                    {
                        var prompt = $"安装 {Path.GetFileName(_selectedPatchFile)}？\n\n" +
                            $"当前的 {_installed.Label()} 将移入 ShooterGame\\GUGU-Backups。\n" +
                            "本地包使用自带的译文和字体。";
                        if (MessageBox.Show(this, prompt, "备份并安装本地汉化", MessageBoxButton.YesNo,
                            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    }
                    await InstallPatchAsync();
                }
                else
                {
                    txtInstallStatus.Text = "正在校验并安装 " + package.Label();
                    await Task.Run(() => PatchLibrary.Change(_gamePath, _installed, package, _selectedPatchFile));
                }
                ClearLocalSelection();
                txtPatchMessage.Text = "本地安装完成，重启游戏后生效。";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"安装失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                txtInstallStatus.Text = $"安装失败：{ex.Message}";
                installProgressBar.SetResourceReference(Control.ForegroundProperty, "ArkDangerBrush");
                txtInstallProgress.Text = "安装失败";
                txtInstallProgress.SetResourceReference(TextBlock.ForegroundProperty, "ArkDangerBrush");
            }
            finally
            {
                await IdentifyAsync(true);
                SetPatchBusy(false);
                if (_patchConflict && _recoverable?.IsLocal != true) txtPatchMessage.Text = Hint();
            }
        }

        private string DetectArkGamePath()
        {
            // 方法1：从Steam注册表检测
            try
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam"))
                {
                    if (key != null)
                    {
                        string steamPath = key.GetValue("InstallPath") as string;
                        if (!string.IsNullOrEmpty(steamPath))
                        {
                            // 检查默认Steam库
                            string defaultLibrary = Path.Combine(steamPath, "steamapps\\common\\ARK Survival Ascended");
                            if (ValidateArkGamePath(defaultLibrary))
                            {
                                return defaultLibrary;
                            }

                            // 检查libraryfolders.vdf中的其他库
                            string libraryFile = Path.Combine(steamPath, "steamapps\\libraryfolders.vdf");
                            if (File.Exists(libraryFile))
                            {
                                string[] lines = File.ReadAllLines(libraryFile);
                                foreach (string line in lines)
                                {
                                    if (line.Contains("\"path\""))
                                    {
                                        string path = ExtractPathFromVdf(line);
                                        if (!string.IsNullOrEmpty(path))
                                        {
                                            string arkPath = Path.Combine(path, "steamapps\\common\\ARK Survival Ascended");
                                            if (ValidateArkGamePath(arkPath))
                                            {
                                                return arkPath;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            // 方法2：搜索所有磁盘驱动器
            DriveInfo[] drives = DriveInfo.GetDrives();
            foreach (DriveInfo drive in drives)
            {
                // 只检查固定磁盘（跳过光驱、网络驱动器等）
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                    continue;

                // 搜索常见Steam库路径
                string[] possiblePaths = new string[]
                {
                    Path.Combine(drive.Name, "SteamLibrary\\steamapps\\common\\ARK Survival Ascended"),
                    Path.Combine(drive.Name, "Steam\\steamapps\\common\\ARK Survival Ascended"),
                    Path.Combine(drive.Name, "Program Files (x86)\\Steam\\steamapps\\common\\ARK Survival Ascended"),
                    Path.Combine(drive.Name, "Program Files\\Steam\\steamapps\\common\\ARK Survival Ascended")
                };

                foreach (string path in possiblePaths)
                {
                    if (ValidateArkGamePath(path))
                    {
                        return path;
                    }
                }
            }

            return null;
        }

        private string ExtractPathFromVdf(string line)
        {
            try
            {
                int firstQuote = line.IndexOf('\"', line.IndexOf("\"path\"") + 6);
                int secondQuote = line.IndexOf('\"', firstQuote + 1);
                if (firstQuote > 0 && secondQuote > firstQuote)
                {
                    return line.Substring(firstQuote + 1, secondQuote - firstQuote - 1).Replace("\\\\", "\\");
                }
            }
            catch { }
            return null;
        }

        private bool ValidateArkGamePath(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
                return false;

            // 检查关键目录
            string shooterGamePath = Path.Combine(path, "ShooterGame");
            string contentPaksPath = Path.Combine(path, "ShooterGame\\Content\\Paks");
            string binariesPath = Path.Combine(path, "ShooterGame\\Binaries\\Win64");
            
            return Directory.Exists(shooterGamePath) && 
                   (Directory.Exists(contentPaksPath) || Directory.Exists(binariesPath));
        }

        private void ProcessPatchFile(string filePath)
        {
            ClearLocalSelection();
            installProgressBar.BeginAnimation(ProgressBar.ValueProperty, null);
            installProgressBar.Value = 0;
            txtInstallProgress.Text = "0%";

            // 首先检查是否已选择游戏路径
            if (string.IsNullOrEmpty(_gamePath))
            {
                txtInstallStatus.Text = "请先选择游戏目录。";
                return;
            }
            
            if (!File.Exists(filePath))
            {
                txtInstallStatus.Text = "文件不存在！";
                return;
            }

            if (!Path.GetExtension(filePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                txtInstallStatus.Text = "请选择 ZIP 文件。";
                return;
            }

            txtSelectedFile.Text = Path.GetFileName(filePath);

            // 分析压缩包内容
            try
            {
                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(filePath);
                int pakCount = analysis.PatchFiles.Count(file => file.Extension == ".pak");
                int ucasCount = analysis.PatchFiles.Count(file => file.Extension == ".ucas");
                int utocCount = analysis.PatchFiles.Count(file => file.Extension == ".utoc");

                if (!analysis.IsValid)
                {
                    txtInstallStatus.Text = analysis.ErrorMessage;
                    AnimateDropZone(false);
                    return;
                }

                _selectedPatchFile = filePath;
                _selectedPatchAnalysis = analysis;
                txtDropHint.Text = "更换 ZIP 文件";
                localActions.Visibility = Visibility.Visible;
                catalogActions.Visibility = Visibility.Collapsed;
                var parts = new List<string>();
                if (pakCount > 0) parts.Add($"{pakCount} PAK");
                if (ucasCount > 0) parts.Add($"{ucasCount} UCAS");
                if (utocCount > 0) parts.Add($"{utocCount} UTOC");
                if (analysis.FontDll != null) parts.Add("包含 winhttp.dll，仅安装可信来源");
                txtInstallStatus.Text = string.Join("  ·  ", parts);
                btnInstall.IsEnabled = !_patchConflict && !string.IsNullOrEmpty(_gamePath);
                AnimateDropZone(false, true);
            }
            catch (Exception ex)
            {
                txtInstallStatus.Text = $"读取压缩包失败：{ex.Message}";
                btnInstall.IsEnabled = false;
                AnimateDropZone(false);
            }
        }

        private async Task InstallPatchAsync()
        {
            txtInstallStatus.Text = "正在安装补丁...\n";
            installProgressPanel.Visibility = Visibility.Visible;
            installProgressBar.SetResourceReference(Control.ForegroundProperty, "ArkSuccessBrush");
            txtInstallProgress.SetResourceReference(TextBlock.ForegroundProperty, "ArkSuccessBrush");
            UpdateInstallProgress(0);
            PatchPackageAnalysis analysis = _selectedPatchAnalysis ??
                PatchPackageAnalyzer.Analyze(_selectedPatchFile);
            string patchFile = _selectedPatchFile;
            string gamePath = _gamePath;
            IProgress<PatchInstallProgress> progress = new Progress<PatchInstallProgress>(update =>
            {
                txtInstallStatus.Text = $"正在安装补丁：{update.CompletedFiles}/{update.TotalFiles}\n{update.FileName}";
                double percent = update.TotalFiles == 0
                    ? 0
                    : update.CompletedFiles * 100d / update.TotalFiles;
                UpdateInstallProgress(percent);
            });

            PatchInstallationResult result = await Task.Run(() => PatchPackageInstaller.Install(
                patchFile,
                gamePath,
                analysis,
                update => progress.Report(update),
                _installed));

            foreach (string fileName in result.InstalledFiles)
            {
                string description = fileName.Equals("winhttp.dll", StringComparison.OrdinalIgnoreCase)
                    ? "安装字体补丁"
                    : "安装汉化补丁";
                txtInstallStatus.Text += $"{description}：{fileName}\n";
            }

            UpdateInstallProgress(100);
            txtInstallStatus.Text += $"\n✓ 安装完成！共安装 {result.InstalledCount} 个文件。";

            string message = $"汉化补丁安装成功！\n\n共安装 {result.InstalledCount} 个文件。";
            if (result.BackupDirectory != null)
                message += "\n旧汉化已备份至\n" + result.BackupDirectory;
            message += "\n请重启游戏以应用补丁。";

            MessageBox.Show(message, "安装成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void UpdateInstallProgress(double percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            double previous = installProgressBar.Value;
            installProgressBar.BeginAnimation(ProgressBar.ValueProperty, null);
            installProgressBar.Value = percent;
            txtInstallProgress.Text = $"{percent:0}%";

            if (!MotionEnabled)
            {
                return;
            }

            var animation = new DoubleAnimation(previous, percent, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            installProgressBar.BeginAnimation(ProgressBar.ValueProperty, animation, HandoffBehavior.SnapshotAndReplace);
        }

        // ==================== 地图标记功能 ====================

        /// <summary>
        /// 直接检测配置文件（备用方法）
        /// </summary>
        private string DetectConfigFile()
        {
            try
            {
                // 搜索所有固定磁盘
                DriveInfo[] drives = DriveInfo.GetDrives();
                foreach (DriveInfo drive in drives)
                {
                    if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                        continue;

                    // 常见配置文件路径
                    string[] possiblePaths = new string[]
                    {
                        Path.Combine(drive.Name, "SteamLibrary\\steamapps\\common\\ARK Survival Ascended\\ShooterGame\\Saved\\Config\\Windows\\GameUserSettings.ini"),
                        Path.Combine(drive.Name, "Steam\\steamapps\\common\\ARK Survival Ascended\\ShooterGame\\Saved\\Config\\Windows\\GameUserSettings.ini"),
                        Path.Combine(drive.Name, "Program Files (x86)\\Steam\\steamapps\\common\\ARK Survival Ascended\\ShooterGame\\Saved\\Config\\Windows\\GameUserSettings.ini"),
                        Path.Combine(drive.Name, "Program Files\\Steam\\steamapps\\common\\ARK Survival Ascended\\ShooterGame\\Saved\\Config\\Windows\\GameUserSettings.ini")
                    };

                    foreach (string path in possiblePaths)
                    {
                        if (File.Exists(path))
                        {
                            return path;
                        }
                    }
                }
            }
            catch { }
            
            return null;
        }

        /// <summary>
        /// 导出预设 - 将当前标记导出为文件
        /// </summary>
        private void BtnExportPreset_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(_configFilePath) || !File.Exists(_configFilePath))
                {
                    MessageBox.Show("请先检测配置文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 读取当前标记
                string currentMarkers = MarkerStore.Load(_configFilePath).Export();
                if (string.IsNullOrEmpty(currentMarkers))
                {
                    MessageBox.Show("当前没有地图标记可导出！", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                // 选择保存位置
                var dialog = new SaveFileDialog
                {
                    Title = "导出地图标记预设",
                    Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*",
                    FileName = $"MapMarkers_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
                };

                if (dialog.ShowDialog() == true)
                {
                    File.WriteAllText(dialog.FileName, currentMarkers);
                    txtMarkerStatus.Text = $"已导出 {Path.GetFileName(dialog.FileName)}";
                    txtMarkerStatus.SetResourceReference(TextBlock.ForegroundProperty, "ArkTextPrimaryBrush");
                    MessageBox.Show($"地图标记已成功导出到：\n{dialog.FileName}", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"导出失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ==================== 预设库功能 ====================

        private string _previewContent = "";
        private string _customPresetFolder = "";

        // 内置预设定义
        private readonly Dictionary<string, string> _builtInPresets = new Dictionary<string, string>
        {
            { "孤岛神器坐标", @"SavedMinimapMarks=(Name=""智慧"",CustomTag=""导航点0"",Location=(X=-32232.600000,Y=-83667.600000,Z=-6757.149414),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=False,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)
SavedMinimapMarks=(Name=""猎手"",CustomTag=""导航点3"",Location=(X=48006.000000,Y=268147.800000,Z=-15000.000000),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=True,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)
SavedMinimapMarks=(Name=""吞噬"",CustomTag=""导航点2"",Location=(X=276377.400000,Y=-270891.000000,Z=-15000.000000),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=False,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)
SavedMinimapMarks=(Name=""稳重"",CustomTag=""导航点1"",Location=(X=288036.000000,Y=136474.200000,Z=-15000.000000),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=False,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)
SavedMinimapMarks=(Name=""团结"",CustomTag=""导航点4"",Location=(X=88468.200000,Y=183794.400000,Z=-15000.000000),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=False,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)
SavedMinimapMarks=(Name=""免疫"",CustomTag=""导航点5"",Location=(X=-82981.800000,Y=97383.600000,Z=-9356.626953),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=False,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)
SavedMinimapMarks=(Name=""强壮"",CustomTag=""导航点6"",Location=(X=-187909.200000,Y=-161163.000000,Z=-6237.276367),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=True,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)
SavedMinimapMarks=(Name=""狡诈"",CustomTag=""导航点7"",Location=(X=267462.000000,Y=-28117.800000,Z=-43119.218750),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=True,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)
SavedMinimapMarks=(Name=""天主"",CustomTag=""导航点8"",Location=(X=-253060.200000,Y=-243459.000000,Z=-10136.455078),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=True,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)
SavedMinimapMarks=(Name=""残暴"",CustomTag=""导航点9"",Location=(X=-223570.800000,Y=87096.600000,Z=-15000.000000),Color=(R=0.093522,G=1.000000,B=0.000000,A=1.000000),ID=232,MarkIcon=""/Script/Engine.Texture2D'/Game/PrimalEarth/UI/Textures/T_UI_HUDPointOfInterest_Location.T_UI_HUDPointOfInterest_Location'"",MapName=""TheIsland_WP"",bIsShowing=True,IconColor=(R=1.000000,G=1.000000,B=1.000000,A=1.000000),bIsShowingText=True,CharacterID=-1,CharacterIsPlayer=False)" }
        };

        /// <summary>
        /// 初始化预设库（在窗口加载时调用）
        /// </summary>
        private void InitializePresetLibrary()
        {
            if (_markers == null && !string.IsNullOrEmpty(_gamePath))
            {
                var file = Path.Combine(_gamePath, "ShooterGame", "Saved", "Config", "Windows", "GameUserSettings.ini");
                if (File.Exists(file)) LoadMarkerConfig(file);
            }
            LoadBuiltInPresets();
        }

        /// <summary>
        /// 预设来源切换
        /// </summary>
        private void CmbPresetSource_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbPresetSource == null || btnSelectPresetFolder == null || previewMarkerList == null) return;

            if (cmbPresetSource.SelectedIndex == 0)
            {
                // 内置预设
                btnSelectPresetFolder.Visibility = Visibility.Collapsed;
                LoadBuiltInPresets();
            }
            else
            {
                // 自定义文件夹
                btnSelectPresetFolder.Visibility = Visibility.Visible;
                if (!string.IsNullOrEmpty(_customPresetFolder) && Directory.Exists(_customPresetFolder))
                {
                    LoadPresetsFromFolder(_customPresetFolder);
                }
                else
                {
                    ShowEmptyPresetList("尚未选择目录");
                }
            }
        }

        /// <summary>
        /// 选择预设文件夹
        /// </summary>
        private void BtnSelectPresetFolder_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择预设文件夹";
                dialog.ShowNewFolderButton = true;

                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _customPresetFolder = dialog.SelectedPath;
                    LoadPresetsFromFolder(_customPresetFolder);
                }
            }
        }

        /// <summary>
        /// 加载内置预设
        /// </summary>
        private void LoadBuiltInPresets()
        {
            presetLibraryList.Children.Clear();

            foreach (var preset in _builtInPresets)
            {
                var markers = ParseMarkersFromContent(preset.Value);
                AddPresetItem(preset.Key, markers.Count, true, preset.Value);
            }

            if (_builtInPresets.Count == 0)
            {
                ShowEmptyPresetList("暂无内置预设");
            }
        }

        /// <summary>
        /// 从文件夹加载预设
        /// </summary>
        private void LoadPresetsFromFolder(string folderPath)
        {
            presetLibraryList.Children.Clear();

            try
            {
                var txtFiles = Directory.GetFiles(folderPath, "*.txt");
                
                if (txtFiles.Length == 0)
                {
                    ShowEmptyPresetList("该文件夹中没有找到预设文件(.txt)");
                    return;
                }

                foreach (var file in txtFiles)
                {
                    try
                    {
                        string content = File.ReadAllText(file).Trim();
                        var markers = ParseMarkersFromContent(content);
                        
                        if (markers.Count > 0)
                        {
                            string fileName = Path.GetFileNameWithoutExtension(file);
                            AddPresetItem(fileName, markers.Count, false, content, file);
                        }
                    }
                    catch { }
                }

                if (presetLibraryList.Children.Count == 0)
                {
                    ShowEmptyPresetList("未找到有效的预设文件");
                }
            }
            catch (Exception ex)
            {
                ShowEmptyPresetList($"读取文件夹失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 添加预设项到列表
        /// </summary>
        private void AddPresetItem(string name, int markerCount, bool isBuiltIn, string content, string filePath = null)
        {
            var choice = new RadioButton
            {
                Content = name,
                GroupName = "MarkerPresets",
                Height = 54,
                ToolTip = filePath ?? name,
                Tag = "M12,22 C10,20 4,14 4,9 A8,8 0 1 1 20,9 C20,14 14,20 12,22 Z M15,9 A3,3 0 1 1 14.99,8.9",
                Style = (Style)FindResource("ChoiceTile")
            };
            System.Windows.Automation.AutomationProperties.SetHelpText(choice, $"{markerCount} 个标记");
            choice.Checked += (s, e) => LoadPresetContent(name, content);
            choice.Click += (s, e) => ShowMarkerPreview();
            presetLibraryList.Children.Add(choice);
            if (presetLibraryList.Children.Count == 1) choice.IsChecked = true;
        }

        private void ResetPreview(string title)
        {
            _previewContent = "";
            _previewTitle = title;
            txtPreviewInfo.SetResourceReference(TextBlock.ForegroundProperty, "ArkTextMutedBrush");
            previewMarkerList.Children.Clear();
            ShowMarkerPreview();
        }

        private void LoadPresetContent(string name, string content)
        {
            var markers = ParseMarkersFromContent(content);
            if (markers.Count == 0)
            {
                ResetPreview("未找到有效标记");
                txtPreviewInfo.SetResourceReference(TextBlock.ForegroundProperty, "ArkDangerBrush");
                return;
            }

            _previewContent = content;
            _previewTitle = $"{name}  ·  {markers.Count} 个标记";
            txtPreviewInfo.SetResourceReference(TextBlock.ForegroundProperty, "ArkTextPrimaryBrush");
            DisplayPreviewMarkers(markers);
            ShowMarkerPreview();
        }

        /// <summary>
        /// 显示空预设列表提示
        /// </summary>
        private void ShowEmptyPresetList(string message)
        {
            presetLibraryList.Children.Clear();
            ResetPreview("标记预览");
            var emptyText = new TextBlock
            {
                Text = message,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 15, 0, 15),
                TextWrapping = TextWrapping.Wrap
            };
            emptyText.SetResourceReference(TextBlock.ForegroundProperty, "ArkTextMutedBrush");
            presetLibraryList.Children.Add(emptyText);
        }

        // ==================== 预设预览功能 ====================

        /// <summary>
        /// 选择预设文件进行预览
        /// </summary>
        private void BtnSelectPresetPreview_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择预设文件进行预览",
                Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*"
            };

            if (dialog.ShowDialog() != true) return;

            foreach (var choice in presetLibraryList.Children.OfType<RadioButton>())
                choice.IsChecked = false;
            try
            {
                LoadPresetContent(Path.GetFileName(dialog.FileName), File.ReadAllText(dialog.FileName).Trim());
            }
            catch (Exception ex)
            {
                ResetPreview("读取失败，" + ex.Message);
                txtPreviewInfo.SetResourceReference(TextBlock.ForegroundProperty, "ArkDangerBrush");
            }
        }

        /// <summary>
        /// 解析标记内容
        /// </summary>
        private List<MarkerInfo> ParseMarkersFromContent(string content)
        {
            var markers = new List<MarkerInfo>();
            string[] lines = content.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string line in lines)
            {
                string trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                // 提取标记信息
                string markerData = trimmed;
                if (trimmed.StartsWith("SavedMinimapMarks="))
                {
                    markerData = trimmed.Substring("SavedMinimapMarks=".Length);
                }

                // 整个预览必须与最终写入的行一致，避免把无关文本当成标记。
                if (markerData.Contains("\0") || !markerData.StartsWith("(") || !markerData.EndsWith(")") ||
                    !markerData.Contains("Location=("))
                    return new List<MarkerInfo>();

                // 解析Name
                string name = ExtractValue(markerData, "Name");
                if (string.IsNullOrEmpty(name)) name = "未命名标记";

                // 解析MapName
                string mapName = ExtractValue(markerData, "MapName");
                if (string.IsNullOrEmpty(mapName)) mapName = "未知地图";

                // 解析Location
                string location = "";
                int locStart = markerData.IndexOf("Location=(");
                if (locStart >= 0)
                {
                    int locEnd = markerData.IndexOf(")", locStart + 10);
                    if (locEnd > locStart)
                    {
                        string locData = markerData.Substring(locStart + 10, locEnd - locStart - 10);
                        string x = ExtractCoord(locData, "X");
                        string y = ExtractCoord(locData, "Y");
                        if (!string.IsNullOrEmpty(x) && !string.IsNullOrEmpty(y))
                        {
                            location = $"{x}  /  {y}";
                        }
                    }
                }

                if (location.Length == 0) return new List<MarkerInfo>();
                markers.Add(new MarkerInfo
                {
                    Name = name,
                    MapName = mapName,
                    Location = location
                });
            }

            return markers;
        }

        /// <summary>
        /// 提取字符串值
        /// </summary>
        private string ExtractValue(string data, string key)
        {
            string pattern = key + "=\"";
            int start = data.IndexOf(pattern);
            if (start < 0) return "";

            start += pattern.Length;
            int end = data.IndexOf("\"", start);
            if (end < 0) return "";

            return data.Substring(start, end - start);
        }

        /// <summary>
        /// 提取坐标值
        /// </summary>
        private string ExtractCoord(string data, string key)
        {
            string pattern = key + "=";
            int start = data.IndexOf(pattern);
            if (start < 0) return "";

            start += pattern.Length;
            int end = data.IndexOfAny(new[] { ',', ')' }, start);
            if (end < 0) end = data.Length;

            string value = data.Substring(start, end - start).Trim();
            // 简化显示，只保留整数部分
            if (double.TryParse(value, out double num))
            {
                return ((int)num).ToString();
            }
            return value;
        }

        /// <summary>
        /// 显示预览标记列表
        /// </summary>
        private void DisplayPreviewMarkers(List<MarkerInfo> markers)
        {
            previewMarkerList.Children.Clear();
            markerScroll.ScrollToTop();
            foreach (var marker in markers)
            {
                var row = new Grid { Margin = new Thickness(14, 0, 14, 0), Height = 29 };
                string[] values = { marker.Name, marker.MapName == "TheIsland_WP" ? "孤岛" : marker.MapName, marker.Location };
                double[] widths = { 1.1, 1, 1.3 };
                for (int col = 0; col < values.Length; col++)
                {
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[col], GridUnitType.Star) });
                    var cell = new TextBlock
                    {
                        Text = values[col],
                        ToolTip = col == 1 ? marker.MapName : values[col],
                        FontSize = 12,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextAlignment = col == 2 ? TextAlignment.Right : TextAlignment.Left,
                        Padding = new Thickness(0, 0, col == 2 ? 0 : 6, 0)
                    };
                    cell.SetResourceReference(TextBlock.ForegroundProperty, col == 0 ? "ArkTextPrimaryBrush" : "ArkTextSecondaryBrush");
                    Grid.SetColumn(cell, col);
                    row.Children.Add(cell);
                }

                var divider = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = row };
                divider.SetResourceReference(Border.BorderBrushProperty, "ArkBorderBrush");
                previewMarkerList.Children.Add(divider);
            }
        }

        /// <summary>
        /// 标记信息类
        /// </summary>
        private class MarkerInfo
        {
            public string Name { get; set; }
            public string MapName { get; set; }
            public string Location { get; set; }
        }
    }
}
