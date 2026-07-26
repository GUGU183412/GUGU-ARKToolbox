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
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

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

        // 连点器相关变量
        private DispatcherTimer _clickTimer;
        private bool _isClicking = false;
        private byte _currentKey = 0x41; // 默认 'A' 键
        
        // 长按功能相关变量
        private bool _isHolding = false;

        // 汉化补丁相关变量
        private string _gamePath = "";
        private string _selectedPatchFile = "";
        private PatchPackageAnalysis _selectedPatchAnalysis;
        
        // 地图标记相关变量
        private string _configFilePath = "";

        // Effect settings mapping
        private Dictionary<string, string> effectCommands = new Dictionary<string, string>
        {
            { "DiffuseIndirect", "r.Lumen.DiffuseIndirect.Allow" },
            { "WaterReflection", "r.Water.SingleLayer.Reflection" },
            { "VolumetricFog", "r.VolumetricFog" },
            { "Grass", "grass.Enable" },
            { "DistanceFieldShadowing", "r.DistanceFieldShadowing" },
            { "VolumetricCloud", "r.VolumetricCloud" },
            { "WaterSingleLayer", "r.Water.SingleLayer" },
            { "Fog", "r.fog" }
        };

        public MainWindow()
        {
            InitializeComponent();
            
            // 初始化连点器定时器
            _clickTimer = new DispatcherTimer();
            _clickTimer.Interval = TimeSpan.FromMilliseconds(100); // 0.1秒间隔
            _clickTimer.Tick += ClickTimer_Tick;
            
            // 注册单选按钮事件
            rbKeyboard.Checked += RbKeyboard_Checked;
            rbMouse.Checked += RbMouse_Checked;
            
            // 注册全局热键
            this.Loaded += MainWindow_Loaded;
            this.Closed += MainWindow_Closed;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            PlayWindowEntrance();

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
            // 停止连点器
            if (_isClicking)
            {
                _clickTimer.Stop();
            }
            
            // 停止长按
            if (_isHolding)
            {
                if (rbKeyboard.IsChecked == true)
                {
                    keybd_event(_currentKey, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                }
                else
                {
                    int selectedIndex = cmbMouseButton.SelectedIndex;
                    SimulateMouseUp(selectedIndex);
                }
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
            // 完全退出程序
            Application.Current.Shutdown();
        }

        private bool MotionEnabled => SystemParameters.ClientAreaAnimation;

        private Brush ThemeBrush(string key)
        {
            return (Brush)FindResource(key);
        }

        private void PlayWindowEntrance()
        {
            Shell.Opacity = 1;
            ShellTranslate.Y = 0;
            if (!MotionEnabled)
            {
                return;
            }

            Shell.Opacity = 0;
            ShellTranslate.Y = 12;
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

        private void SelectAllButton_Click(object sender, RoutedEventArgs e)
        {
            // 全选所有复选框
            chkRemoveSomeLight.IsChecked = true;
            chkRemoveWaterSurface.IsChecked = true;
            chkRemoveUnderwater.IsChecked = true;
            chkRemoveVolumetricCloud.IsChecked = true;
            chkRemoveWaterReflection.IsChecked = true;
            chkCloseSomeTreeLight.IsChecked = true;
            chkRemoveGroundGrass.IsChecked = true;
            chkRemoveFog.IsChecked = true;
        }

        private void ClearAllButton_Click(object sender, RoutedEventArgs e)
        {
            // 清空所有复选框
            chkRemoveSomeLight.IsChecked = false;
            chkRemoveWaterSurface.IsChecked = false;
            chkRemoveUnderwater.IsChecked = false;
            chkRemoveVolumetricCloud.IsChecked = false;
            chkRemoveWaterReflection.IsChecked = false;
            chkCloseSomeTreeLight.IsChecked = false;
            chkRemoveGroundGrass.IsChecked = false;
            chkRemoveFog.IsChecked = false;
        }

        private void ApplyButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Build command string based on checked options
                // 选中 = 关闭(0)，不选 = 开启(1)
                List<string> commands = new List<string>();

                // 去除一些光影
                commands.Add($"{effectCommands["DiffuseIndirect"]} {(chkRemoveSomeLight.IsChecked == true ? 0 : 1)}");

                // 除水表面
                commands.Add($"{effectCommands["WaterSingleLayer"]} {(chkRemoveWaterSurface.IsChecked == true ? 0 : 1)}");

                // 去除水下黑暗
                commands.Add($"{effectCommands["VolumetricFog"]} {(chkRemoveUnderwater.IsChecked == true ? 0 : 1)}");

                // 去除云层
                commands.Add($"{effectCommands["VolumetricCloud"]} {(chkRemoveVolumetricCloud.IsChecked == true ? 0 : 1)}");

                // 去除水面反光
                commands.Add($"{effectCommands["WaterReflection"]} {(chkRemoveWaterReflection.IsChecked == true ? 0 : 1)}");

                // 关闭一些树林光效
                commands.Add($"{effectCommands["DistanceFieldShadowing"]} {(chkCloseSomeTreeLight.IsChecked == true ? 0 : 1)}");

                // 去除地面一些杂草和小石头
                commands.Add($"{effectCommands["Grass"]} {(chkRemoveGroundGrass.IsChecked == true ? 0 : 1)}");
                
                // 去除雾气
                commands.Add($"{effectCommands["Fog"]} {(chkRemoveFog.IsChecked == true ? 0 : 1)}");

                // 不再需要检查是否为空，因为总是会有命令

                // Combine all commands with pipe separator
                string fullCommand = string.Join("|", commands);

                // Send commands to ARK game
                bool success = SendCommandsToArk(fullCommand);

                if (!success)
                {
                    MessageBox.Show("未找到ARK游戏窗口，请确保游戏正在运行！\n\n命令已复制到剪贴板，您可以手动粘贴到游戏控制台。", 
                        "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Clipboard.SetText(fullCommand);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"发生错误：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private bool SendCommandsToArk(string commands)
        {
            // Try to find ARK game window
            IntPtr arkWindow = FindArkWindow();

            if (arkWindow == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                // Bring ARK window to foreground
                ShowWindow(arkWindow, SW_RESTORE);
                SetForegroundWindow(arkWindow);
                Thread.Sleep(200);

                // Open console with ~ key (波浪号键)
                SendKey(VK_TILDE);
                Thread.Sleep(150);

                // Send the command string
                System.Windows.Forms.SendKeys.SendWait(commands);
                Thread.Sleep(150);

                // Press Enter to execute and close console
                SendKey(VK_RETURN);
                Thread.Sleep(200);  // 等待命令执行完成

                return true;
            }
            catch
            {
                return false;
            }
        }

        private IntPtr FindArkWindow()
        {
            // Try different possible window titles for ARK Ascended
            string[] possibleTitles = new string[]
            {
                "ARK: Survival Ascended",
                "ArkAscended",
                "ARK Survival Ascended",
                "ShooterGame"
            };

            foreach (string title in possibleTitles)
            {
                IntPtr hwnd = FindWindow(null, title);
                if (hwnd != IntPtr.Zero)
                {
                    return hwnd;
                }
            }

            // Try to find by process name
            Process[] processes = Process.GetProcessesByName("ArkAscended");
            if (processes.Length == 0)
            {
                processes = Process.GetProcessesByName("ShooterGame");
            }

            if (processes.Length > 0 && processes[0].MainWindowHandle != IntPtr.Zero)
            {
                return processes[0].MainWindowHandle;
            }

            return IntPtr.Zero;
        }

        private void SendKey(byte keyCode)
        {
            keybd_event(keyCode, 0, 0, UIntPtr.Zero);
            Thread.Sleep(50);
            keybd_event(keyCode, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        // ===== 连点器功能实现 =====

        private void RbKeyboard_Checked(object sender, RoutedEventArgs e)
        {
            pnlKeyboard.Visibility = Visibility.Visible;
            pnlMouse.Visibility = Visibility.Collapsed;
        }

        private void RbMouse_Checked(object sender, RoutedEventArgs e)
        {
            pnlKeyboard.Visibility = Visibility.Collapsed;
            pnlMouse.Visibility = Visibility.Visible;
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
        }

        private void BtnToggle_Click(object sender, RoutedEventArgs e)
        {
            ToggleClicking();
        }
        
        private void BtnHold_Click(object sender, RoutedEventArgs e)
        {
            ToggleHolding();
        }
        
        private void ToggleHolding()
        {
            _isHolding = !_isHolding;
            
            if (_isHolding)
            {
                // 开始长按
                if (rbKeyboard.IsChecked == true)
                {
                    // 键盘长按
                    keybd_event(_currentKey, 0, 0, UIntPtr.Zero);
                }
                else
                {
                    // 鼠标长按
                    int selectedIndex = cmbMouseButton.SelectedIndex;
                    SimulateMouseDown(selectedIndex);
                }
                
                btnHold.Content = "停止长按 (F7)";
                btnHold.Background = ThemeBrush("ArkDangerBrush");
            }
            else
            {
                // 停止长按
                if (rbKeyboard.IsChecked == true)
                {
                    // 键盘抬起
                    keybd_event(_currentKey, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                }
                else
                {
                    // 鼠标抬起
                    int selectedIndex = cmbMouseButton.SelectedIndex;
                    SimulateMouseUp(selectedIndex);
                }
                
                btnHold.Content = "启动长按 (F7)";
                btnHold.Background = ThemeBrush("ArkInfoBrush");
            }
        }

        private void ToggleClicking()
        {
            _isClicking = !_isClicking;
            
            if (_isClicking)
            {
                _clickTimer.Start();
                btnToggle.Content = "暂停连点 (F8)";
                btnToggle.Background = ThemeBrush("ArkDangerBrush");
            }
            else
            {
                _clickTimer.Stop();
                btnToggle.Content = "启动连点 (F8)";
                btnToggle.Background = ThemeBrush("ArkAccentBrush");
            }
        }

        private void ClickTimer_Tick(object sender, EventArgs e)
        {
            if (rbKeyboard.IsChecked == true)
            {
                // 键盘连点
                SimulateKeyPress(_currentKey);
            }
            else
            {
                // 鼠标连点
                int selectedIndex = cmbMouseButton.SelectedIndex;
                SimulateMouseClick(selectedIndex);
            }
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

        private void BtnTest_Click(object sender, RoutedEventArgs e)
        {
            // 测试按钮被点击
            btnTest.Content = "测试点击成功！";
        }

        private void BtnSetCustom_Click(object sender, RoutedEventArgs e)
        {
            // 自定义间隔设置
            string input = txtCustomInterval.Text.Trim();
            
            // 尝试解析输入的数值
            if (double.TryParse(input, out double seconds))
            {
                // 验证范围：0.01 到 100 秒
                if (seconds >= 0.01 && seconds <= 100)
                {
                    // 设置定时器间隔（转换为毫秒）
                    _clickTimer.Interval = TimeSpan.FromSeconds(seconds);
                    
                    // 计算每秒点击次数
                    double clicksPerSecond = 1.0 / seconds;
                    string frequency;
                    
                    if (clicksPerSecond >= 1)
                    {
                        frequency = $"每秒{clicksPerSecond:F1}次";
                    }
                    else
                    {
                        double secondsPerClick = 1.0 / clicksPerSecond;
                        frequency = $"每{secondsPerClick:F1}秒1次";
                    }
                    
                    // 更新状态显示
                    txtIntervalStatus.Text = $"当前间隔：{seconds}秒（{frequency}）";
                    
                    MessageBox.Show($"自定义间隔设置成功！\n\n间隔：{seconds}秒\n频率：{frequency}", 
                        "设置成功", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("间隔时间超出范围！\n\n请输入 0.01 到 100 之间的数值。\n\n示例：\n• 0.01 = 极速（每秒100次）\n• 0.1 = 快速（每秒10次）\n• 1 = 正常（每秒1次）\n• 5 = 慢速（每5秒1次）", 
                        "输入错误", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else
            {
                MessageBox.Show("输入格式错误！\n\n请输入有效的数字。\n\n正确示例：\n• 0.1（快速）\n• 1（正常）\n• 5（慢速）\n• 0.01（极速）", 
                    "输入错误", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnHighSpeed_Click(object sender, RoutedEventArgs e)
        {
            // 高速模式：0.1秒间隔
            _clickTimer.Interval = TimeSpan.FromMilliseconds(100);
            txtCustomInterval.Text = "0.1";
            txtIntervalStatus.Text = "当前间隔：0.1秒（每秒10次）";
            MessageBox.Show("已切换到高速模式\n\n间隔：0.1秒\n频率：每秒10次", 
                "模式切换", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnUltraSpeed_Click(object sender, RoutedEventArgs e)
        {
            // 极速模式：0.01秒间隔
            _clickTimer.Interval = TimeSpan.FromMilliseconds(10);
            txtCustomInterval.Text = "0.01";
            txtIntervalStatus.Text = "当前间隔：0.01秒（每秒100次）";
            MessageBox.Show("已切换到极速模式\n\n间隔：0.01秒\n频率：每秒100次", 
                "模式切换", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ===== 汉化补丁安装功能实现 =====

        private void GamePath_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            // 双击游戏路径框，打开文件夹选择对话框
            var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "请选择ARK游戏安装目录",
                ShowNewFolderButton = false
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string selectedPath = dialog.SelectedPath;
                
                // 验证是否是有效的ARK游戏目录
                if (Directory.Exists(Path.Combine(selectedPath, "ShooterGame")))
                {
                    _gamePath = selectedPath;
                    txtGamePath.Text = selectedPath;
                    txtGamePath.Foreground = ThemeBrush("ArkTextPrimaryBrush");
                    MessageBox.Show($"游戏路径设置成功！\n\n路径：{selectedPath}", 
                        "成功", MessageBoxButton.OK, MessageBoxImage.Information);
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
            // 双击拖放区域，打开文件选择对话框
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
            txtInstallStatus.Text = "正在检测游戏路径...";
            string detectedPath = DetectArkGamePath();
            
            if (!string.IsNullOrEmpty(detectedPath))
            {
                _gamePath = detectedPath;
                txtGamePath.Text = detectedPath;
                txtInstallStatus.Text = "游戏路径检测成功！";
            }
            else
            {
                txtGamePath.Text = "未检测到游戏路径";
                txtInstallStatus.Text = "未能自动检测到游戏路径，请手动选择游戏目录。";
            }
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
            string borderKey = isActive ? "ArkAccentBrush" : accepted ? "ArkSuccessBrush" : "ArkBorderStrongBrush";
            dropZone.BorderBrush = ThemeBrush(borderKey);
            dropZone.Background = isActive
                ? new SolidColorBrush(Color.FromRgb(32, 42, 38))
                : ThemeBrush("ArkBackgroundBrush");
            txtDropHint.Foreground = ThemeBrush(isActive ? "ArkAccentBrush" : accepted ? "ArkSuccessBrush" : "ArkTextSecondaryBrush");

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
                btnInstall.IsEnabled = false;
                await InstallPatchAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"安装失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                txtInstallStatus.Text = $"安装失败：{ex.Message}";
                installProgressBar.Foreground = ThemeBrush("ArkDangerBrush");
                txtInstallProgress.Text = "安装失败";
                txtInstallProgress.Foreground = ThemeBrush("ArkDangerBrush");
            }
            finally
            {
                btnInstall.IsEnabled = _selectedPatchAnalysis != null &&
                    _selectedPatchAnalysis.IsValid &&
                    !string.IsNullOrEmpty(_gamePath);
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
            AnimateDropZone(false);
            _selectedPatchFile = "";
            _selectedPatchAnalysis = null;
            btnInstall.IsEnabled = false;
            installProgressPanel.Visibility = Visibility.Collapsed;
            installProgressBar.BeginAnimation(ProgressBar.ValueProperty, null);
            installProgressBar.Value = 0;
            txtInstallProgress.Text = "0%";

            // 首先检查是否已选择游戏路径
            if (string.IsNullOrEmpty(_gamePath))
            {
                MessageBox.Show("请先选择游戏路径！\n\n提示：双击上方的游戏路径文本框可以手动选择路径。", 
                    "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            
            if (!File.Exists(filePath))
            {
                txtInstallStatus.Text = "文件不存在！";
                return;
            }

            if (!Path.GetExtension(filePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("请选择ZIP格式的压缩包！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            txtSelectedFile.Text = $"已选择：{Path.GetFileName(filePath)}";

            // 分析压缩包内容
            try
            {
                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(filePath);
                int pakCount = analysis.PatchFiles.Count(file => file.Extension == ".pak");
                int ucasCount = analysis.PatchFiles.Count(file => file.Extension == ".ucas");
                int utocCount = analysis.PatchFiles.Count(file => file.Extension == ".utoc");

                StringBuilder info = new StringBuilder("压缩包内容：\n");
                if (pakCount > 0)
                    info.AppendLine($"✓ 汉化补丁文件 (.pak)：{pakCount}");
                if (ucasCount > 0)
                    info.AppendLine($"✓ IoStore 数据文件 (.ucas)：{ucasCount}");
                if (utocCount > 0)
                    info.AppendLine($"✓ IoStore 索引文件 (.utoc)：{utocCount}");
                if (analysis.FontDll != null)
                    info.AppendLine("✓ 字体补丁文件 (winhttp.dll)：1");

                if (!analysis.IsValid)
                {
                    info.AppendLine("⚠ 补丁包校验失败：");
                    info.Append(analysis.ErrorMessage);
                    txtInstallStatus.Text = info.ToString();
                    AnimateDropZone(false);
                    return;
                }

                _selectedPatchFile = filePath;
                _selectedPatchAnalysis = analysis;
                info.Append("\n准备就绪，可以安装！");
                txtInstallStatus.Text = info.ToString();
                btnInstall.IsEnabled = !string.IsNullOrEmpty(_gamePath);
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
            installProgressBar.Foreground = ThemeBrush("ArkSuccessBrush");
            txtInstallProgress.Foreground = ThemeBrush("ArkSuccessBrush");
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
                update => progress.Report(update)));

            foreach (string fileName in result.DeletedFiles)
            {
                txtInstallStatus.Text += $"删除旧补丁：{fileName}\n";
            }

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
            if (result.DeletedCount > 0)
            {
                message += $"\n已清理旧补丁 {result.DeletedCount} 个。";
            }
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
        /// 检测游戏配置文件路径
        /// </summary>
        private void BtnDetectConfig_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                txtConfigStatus.Text = "⏳ 正在读取配置文件...";
                txtConfigStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
                txtMarkerStatus.Text = "正在检测配置文件...";
                txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
                
                // 先检测游戏路径
                string gamePath = DetectArkGamePath();
                
                if (!string.IsNullOrEmpty(gamePath))
                {
                    // 从游戏路径构建配置文件路径
                    string configPath = Path.Combine(gamePath, "ShooterGame", "Saved", "Config", "Windows", "GameUserSettings.ini");
                    
                    if (File.Exists(configPath))
                    {
                        _configFilePath = configPath;
                        
                        // 读取并显示当前标记数量
                        int markerCount = GetCurrentMarkerCount(configPath);
                        txtCurrentMarkers.Text = $"当前标记数量：{markerCount} 个";
                        
                        // 更新状态显示
                        txtConfigStatus.Text = $"✅ 配置文件已读取（{markerCount} 个标记）";
                        txtConfigStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                        txtMarkerStatus.Text = $"✓ 配置文件读取成功！可以进行预设操作。";
                        txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                        return;
                    }
                }
                
                // 如果游戏路径检测失败，尝试直接搜索配置文件
                string detectedConfig = DetectConfigFile();
                if (!string.IsNullOrEmpty(detectedConfig))
                {
                    _configFilePath = detectedConfig;
                    
                    int markerCount = GetCurrentMarkerCount(detectedConfig);
                    txtCurrentMarkers.Text = $"当前标记数量：{markerCount} 个";
                    
                    txtConfigStatus.Text = $"✅ 配置文件已读取（{markerCount} 个标记）";
                    txtConfigStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                    txtMarkerStatus.Text = $"✓ 配置文件读取成功！可以进行预设操作。";
                    txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                }
                else
                {
                    txtConfigStatus.Text = "❌ 未找到配置文件";
                    txtConfigStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
                    txtMarkerStatus.Text = "✗ 未找到配置文件，请点击上方状态框手动选择。";
                    txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x98, 0x00));
                }
            }
            catch (Exception ex)
            {
                txtConfigStatus.Text = "❌ 读取失败";
                txtConfigStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
                MessageBox.Show($"读取配置文件时出错：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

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
        /// 获取当前配置文件中的标记数量
        /// </summary>
        private int GetCurrentMarkerCount(string configPath)
        {
            try
            {
                string[] lines = File.ReadAllLines(configPath);
                int count = 0;
                
                // 每行一个 SavedMinimapMarks= 就是一个标记
                foreach (string line in lines)
                {
                    if (line.Trim().StartsWith("SavedMinimapMarks="))
                    {
                        count++;
                    }
                }
                
                return count;
            }
            catch { }
            
            return 0;
        }

        /// <summary>
        /// 手动选择配置文件（点击状态框或提示文本）
        /// </summary>
        private void TxtConfigPath_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择游戏配置文件",
                Filter = "配置文件 (GameUserSettings.ini)|GameUserSettings.ini|所有文件 (*.*)|*.*",
                FileName = "GameUserSettings.ini"
            };

            if (dialog.ShowDialog() == true)
            {
                _configFilePath = dialog.FileName;
                
                // 读取标记数量
                int markerCount = GetCurrentMarkerCount(_configFilePath);
                txtCurrentMarkers.Text = $"当前标记数量：{markerCount} 个";
                
                // 更新状态显示
                txtConfigStatus.Text = $"✅ 配置文件已读取（{markerCount} 个标记）";
                txtConfigStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                txtMarkerStatus.Text = "✓ 配置文件读取成功！可以进行预设操作。";
                txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
            }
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
                string currentMarkers = GetCurrentMarkersValue(_configFilePath);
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
                    txtMarkerStatus.Text = $"✓ 导出成功！\n文件：{dialog.FileName}";
                    txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));
                    MessageBox.Show($"地图标记已成功导出到：\n{dialog.FileName}", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"导出失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 添加标记 - 在现有标记基础上添加新标记
        /// </summary>
        private void BtnAddMarkers_Click(object sender, RoutedEventArgs e)
        {
            AddMarkersFromFile();
        }

        /// <summary>
        /// 替换预设 - 完全替换当前标记
        /// </summary>
        private void BtnReplacePreset_Click(object sender, RoutedEventArgs e)
        {
            ReplaceMarkersFromFile("替换预设");
        }

        /// <summary>
        /// 从文件替换标记的通用方法
        /// </summary>
        private void ReplaceMarkersFromFile(string operationName)
        {
            try
            {
                if (string.IsNullOrEmpty(_configFilePath) || !File.Exists(_configFilePath))
                {
                    MessageBox.Show("请先检测配置文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // 选择预设文件
                var dialog = new OpenFileDialog
                {
                    Title = $"{operationName} - 选择预设文件",
                    Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*"
                };

                if (dialog.ShowDialog() != true) return;

                string presetContent = File.ReadAllText(dialog.FileName).Trim();
                if (string.IsNullOrEmpty(presetContent))
                {
                    MessageBox.Show("预设文件为空！", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 备份并写入
                string backupPath = _configFilePath + ".backup";
                File.Copy(_configFilePath, backupPath, true);

                UpdateConfigMarkers(_configFilePath, presetContent, false);

                int newCount = GetCurrentMarkerCount(_configFilePath);
                txtCurrentMarkers.Text = $"当前标记数量：{newCount} 个";
                txtMarkerStatus.Text = $"✓ {operationName}成功！\n新标记数量：{newCount} 个\n备份：{backupPath}";
                txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));

                MessageBox.Show($"{operationName}成功！\n\n新标记数量：{newCount} 个\n已备份原配置\n\n请重启游戏查看效果。",
                    "成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{operationName}失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 从文件添加标记
        /// </summary>
        private void AddMarkersFromFile()
        {
            try
            {
                if (string.IsNullOrEmpty(_configFilePath) || !File.Exists(_configFilePath))
                {
                    MessageBox.Show("请先检测配置文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var dialog = new OpenFileDialog
                {
                    Title = "添加标记 - 选择预设文件",
                    Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*"
                };

                if (dialog.ShowDialog() != true) return;

                string newMarkers = File.ReadAllText(dialog.FileName).Trim();
                if (string.IsNullOrEmpty(newMarkers))
                {
                    MessageBox.Show("预设文件为空！", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 备份
                string backupPath = _configFilePath + ".backup";
                File.Copy(_configFilePath, backupPath, true);

                UpdateConfigMarkers(_configFilePath, newMarkers, true);

                int newCount = GetCurrentMarkerCount(_configFilePath);
                txtCurrentMarkers.Text = $"当前标记数量：{newCount} 个";
                txtMarkerStatus.Text = $"✓ 添加成功！\n当前标记数量：{newCount} 个\n备份：{backupPath}";
                txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));

                MessageBox.Show($"添加标记成功！\n\n当前标记数量：{newCount} 个\n已备份原配置\n\n请重启游戏查看效果。",
                    "成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"添加标记失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 清除所有标记
        /// </summary>
        private void BtnClearAllMarkers_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_configFilePath) || !File.Exists(_configFilePath))
            {
                MessageBox.Show("请先读取配置文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            int currentCount = GetCurrentMarkerCount(_configFilePath);
            if (currentCount == 0)
            {
                MessageBox.Show("当前配置文件中没有地图标记。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 确认清除
            var result = MessageBox.Show(
                $"确定要清除所有地图标记吗？\n\n当前标记数量：{currentCount} 个\n\n此操作将删除配置文件中的所有地图标记，恢复到初始状态。\n已自动备份原配置文件。",
                "确认清除", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes) return;

            try
            {
                // 备份
                string backupPath = _configFilePath + ".backup";
                File.Copy(_configFilePath, backupPath, true);

                // 清除所有标记
                ClearAllMarkers(_configFilePath);

                txtCurrentMarkers.Text = "当前标记数量：0 个";
                txtMarkerStatus.Text = $"✓ 已清除所有标记！\n原有 {currentCount} 个标记已删除\n备份：{backupPath}";
                txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));

                // 更新配置状态显示
                txtConfigStatus.Text = "✅ 配置文件已读取（0 个标记）";

                MessageBox.Show($"清除成功！\n\n已删除 {currentCount} 个标记\n配置文件已恢复到初始状态\n已备份原配置\n\n请重启游戏查看效果。",
                    "成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"清除标记失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 从配置文件中清除所有标记
        /// </summary>
        private void ClearAllMarkers(string configPath)
        {
            string[] lines = File.ReadAllLines(configPath);
            List<string> newLines = new List<string>();

            foreach (string line in lines)
            {
                // 跳过所有标记行
                if (!line.Trim().StartsWith("SavedMinimapMarks="))
                {
                    newLines.Add(line);
                }
            }

            File.WriteAllLines(configPath, newLines);
        }

        /// <summary>
        /// 获取当前标记值（导出用）
        /// </summary>
        private string GetCurrentMarkersValue(string configPath)
        {
            try
            {
                string[] lines = File.ReadAllLines(configPath);
                List<string> markers = new List<string>();
                
                // 收集所有标记行
                foreach (string line in lines)
                {
                    if (line.Trim().StartsWith("SavedMinimapMarks="))
                    {
                        markers.Add(line.Trim());
                    }
                }
                
                // 用换行符连接所有标记
                return string.Join("\n", markers);
            }
            catch { }
            return "";
        }

        /// <summary>
        /// 更新配置文件中的标记
        /// </summary>
        private void UpdateConfigMarkers(string configPath, string newMarkers, bool append)
        {
            string[] lines = File.ReadAllLines(configPath);
            List<string> newLines = new List<string>();
            List<string> existingMarkers = new List<string>();
            
            // 目标区段
            const string targetSection = "[/Script/ShooterGame.ShooterGameUserSettings]";
            int targetSectionIndex = -1;
            int nextSectionIndex = -1;

            // 解析新标记（可能是多行）
            string[] newMarkerLines = newMarkers.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> validNewMarkers = new List<string>();
            
            foreach (string marker in newMarkerLines)
            {
                string trimmed = marker.Trim();
                if (trimmed.StartsWith("SavedMinimapMarks="))
                {
                    validNewMarkers.Add(trimmed);
                }
                else if (!string.IsNullOrWhiteSpace(trimmed))
                {
                    // 如果不是以SavedMinimapMarks=开头，添加前缀
                    validNewMarkers.Add("SavedMinimapMarks=" + trimmed);
                }
            }

            // 第一遍：找到目标区段位置和下一个区段位置
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                
                if (trimmed == targetSection)
                {
                    targetSectionIndex = i;
                }
                else if (targetSectionIndex >= 0 && trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    // 找到目标区段后的下一个区段
                    nextSectionIndex = i;
                    break;
                }
                
                // 收集目标区段内的现有标记
                if (targetSectionIndex >= 0 && (nextSectionIndex < 0 || i < nextSectionIndex))
                {
                    if (trimmed.StartsWith("SavedMinimapMarks="))
                    {
                        existingMarkers.Add(lines[i]);
                    }
                }
            }

            // 如果没有找到下一个区段，设为文件末尾
            if (nextSectionIndex < 0) nextSectionIndex = lines.Length;

            // 第二遍：重建文件内容
            bool markersInserted = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                
                // 跳过目标区段内的旧标记行
                if (i > targetSectionIndex && i < nextSectionIndex && trimmed.StartsWith("SavedMinimapMarks="))
                {
                    // 在遇到第一个标记时插入所有标记
                    if (!markersInserted)
                    {
                        if (append)
                        {
                            // 添加模式：先保留所有现有标记
                            newLines.AddRange(existingMarkers);
                        }
                        // 添加新标记
                        newLines.AddRange(validNewMarkers);
                        markersInserted = true;
                    }
                    // 跳过原有的标记行
                    continue;
                }
                
                newLines.Add(lines[i]);
                
                // 如果目标区段内没有现有标记，在区段头部之后插入
                if (i == targetSectionIndex && existingMarkers.Count == 0 && !markersInserted)
                {
                    newLines.AddRange(validNewMarkers);
                    markersInserted = true;
                }
            }

            // 如果没有找到目标区段，添加到文件末尾（带区段头）
            if (targetSectionIndex < 0 && validNewMarkers.Count > 0)
            {
                newLines.Add("");
                newLines.Add(targetSection);
                newLines.AddRange(validNewMarkers);
            }

            File.WriteAllLines(configPath, newLines);
        }

        // ==================== 预设库功能 ====================

        private string _previewFilePath = "";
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
            LoadBuiltInPresets();
        }

        /// <summary>
        /// 预设来源切换
        /// </summary>
        private void CmbPresetSource_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbPresetSource == null || btnSelectPresetFolder == null) return;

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
                    ShowEmptyPresetList("请点击\"选择文件夹\"按钮选择预设目录");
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
            var itemBorder = new Border
            {
                Background = new SolidColorBrush(isBuiltIn ? Color.FromRgb(0xE3, 0xF2, 0xFD) : Color.FromRgb(0xF5, 0xF5, 0xF5)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 5),
                Cursor = Cursors.Hand,
                BorderBrush = new SolidColorBrush(isBuiltIn ? Color.FromRgb(0x90, 0xCA, 0xF9) : Color.FromRgb(0xE0, 0xE0, 0xE0)),
                BorderThickness = new Thickness(1)
            };

            // 存储内容
            itemBorder.Tag = content;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var infoStack = new StackPanel();
            
            // 预设名称
            var nameText = new TextBlock
            {
                Text = (isBuiltIn ? "📦 " : "📄 ") + name,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33))
            };
            infoStack.Children.Add(nameText);

            // 标记数量
            var countText = new TextBlock
            {
                Text = $"{markerCount} 个标记",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(0x75, 0x75, 0x75))
            };
            infoStack.Children.Add(countText);

            Grid.SetColumn(infoStack, 0);
            grid.Children.Add(infoStack);

            // 使用按钮
            var useButton = new Button
            {
                Content = "使用",
                Background = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(12, 4, 12, 4),
                Cursor = Cursors.Hand,
                Tag = content
            };
            useButton.Click += PresetUseButton_Click;

            // 按钮样式
            var buttonStyle = new Style(typeof(Button));
            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            borderFactory.SetValue(Border.PaddingProperty, new Thickness(12, 4, 12, 4));
            var contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
            contentPresenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            contentPresenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(contentPresenter);
            template.VisualTree = borderFactory;
            buttonStyle.Setters.Add(new Setter(Button.TemplateProperty, template));
            useButton.Style = buttonStyle;

            Grid.SetColumn(useButton, 1);
            grid.Children.Add(useButton);

            itemBorder.Child = grid;

            // 点击整行也可以预览
            itemBorder.MouseLeftButtonDown += (s, args) =>
            {
                if (args.OriginalSource is Button) return;
                LoadPresetContent(name, content);
            };

            presetLibraryList.Children.Add(itemBorder);
        }

        /// <summary>
        /// 预设使用按钮点击
        /// </summary>
        private void PresetUseButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string content)
            {
                LoadPresetContent("选中的预设", content);
            }
        }

        /// <summary>
        /// 加载预设内容到预览区
        /// </summary>
        private void LoadPresetContent(string name, string content)
        {
            _previewContent = content;
            var markers = ParseMarkersFromContent(content);

            if (markers.Count == 0)
            {
                txtPreviewInfo.Text = "❌ 未找到有效标记";
                txtPreviewInfo.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
                previewActionsGrid.Visibility = Visibility.Collapsed;
                ClearPreviewList();
                return;
            }

            txtPreviewInfo.Text = $"📄 {name} - 共 {markers.Count} 个标记";
            txtPreviewInfo.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));

            DisplayPreviewMarkers(markers);
            previewActionsGrid.Visibility = Visibility.Visible;
        }

        /// <summary>
        /// 显示空预设列表提示
        /// </summary>
        private void ShowEmptyPresetList(string message)
        {
            presetLibraryList.Children.Clear();
            var emptyText = new TextBlock
            {
                Text = message,
                Foreground = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99)),
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 15, 0, 15),
                TextWrapping = TextWrapping.Wrap
            };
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

            try
            {
                _previewFilePath = dialog.FileName;
                _previewContent = File.ReadAllText(dialog.FileName).Trim();

                if (string.IsNullOrEmpty(_previewContent))
                {
                    txtPreviewInfo.Text = "❌ 预设文件为空";
                    txtPreviewInfo.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
                    previewActionsGrid.Visibility = Visibility.Collapsed;
                    ClearPreviewList();
                    return;
                }

                // 解析标记
                var markers = ParseMarkersFromContent(_previewContent);

                if (markers.Count == 0)
                {
                    txtPreviewInfo.Text = "❌ 未找到有效标记";
                    txtPreviewInfo.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
                    previewActionsGrid.Visibility = Visibility.Collapsed;
                    ClearPreviewList();
                    return;
                }

                // 更新预览信息
                string fileName = Path.GetFileName(dialog.FileName);
                txtPreviewInfo.Text = $"📄 {fileName} - 共 {markers.Count} 个标记";
                txtPreviewInfo.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));

                // 显示标记列表
                DisplayPreviewMarkers(markers);

                // 显示操作按钮
                previewActionsGrid.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                txtPreviewInfo.Text = $"❌ 读取失败: {ex.Message}";
                txtPreviewInfo.Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0x43, 0x36));
                previewActionsGrid.Visibility = Visibility.Collapsed;
                ClearPreviewList();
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
                            location = $"X:{x}, Y:{y}";
                        }
                    }
                }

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

            foreach (var marker in markers)
            {
                var itemBorder = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5)),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(8, 5, 8, 5),
                    Margin = new Thickness(0, 0, 0, 4)
                };

                var itemStack = new StackPanel();

                // 标记名称
                var nameText = new TextBlock
                {
                    Text = $"📍 {marker.Name}",
                    FontWeight = FontWeights.Bold,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33))
                };
                itemStack.Children.Add(nameText);

                // 地图和坐标
                var infoText = new TextBlock
                {
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88))
                };

                string info = $"🗺️ {marker.MapName}";
                if (!string.IsNullOrEmpty(marker.Location))
                {
                    info += $"  |  📐 {marker.Location}";
                }
                infoText.Text = info;
                itemStack.Children.Add(infoText);

                itemBorder.Child = itemStack;
                previewMarkerList.Children.Add(itemBorder);
            }
        }

        /// <summary>
        /// 清空预览列表
        /// </summary>
        private void ClearPreviewList()
        {
            previewMarkerList.Children.Clear();
            var emptyText = new TextBlock
            {
                Text = "暂无预览内容",
                Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 20, 0, 0)
            };
            previewMarkerList.Children.Add(emptyText);
        }

        /// <summary>
        /// 从预览添加标记
        /// </summary>
        private void BtnPreviewAdd_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_previewContent))
            {
                MessageBox.Show("请先选择预设文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrEmpty(_configFilePath) || !File.Exists(_configFilePath))
            {
                MessageBox.Show("请先读取配置文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // 备份
                string backupPath = _configFilePath + ".backup";
                File.Copy(_configFilePath, backupPath, true);

                UpdateConfigMarkers(_configFilePath, _previewContent, true);

                int newCount = GetCurrentMarkerCount(_configFilePath);
                txtCurrentMarkers.Text = $"当前标记数量：{newCount} 个";
                txtMarkerStatus.Text = $"✓ 添加成功！当前标记数量：{newCount} 个";
                txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));

                MessageBox.Show($"添加标记成功！\n\n当前标记数量：{newCount} 个\n已备份原配置\n\n请重启游戏查看效果。",
                    "成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"添加标记失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 从预览替换标记
        /// </summary>
        private void BtnPreviewReplace_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_previewContent))
            {
                MessageBox.Show("请先选择预设文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrEmpty(_configFilePath) || !File.Exists(_configFilePath))
            {
                MessageBox.Show("请先读取配置文件！", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 确认替换
            var result = MessageBox.Show("确定要替换所有现有标记吗？\n\n此操作将删除当前所有地图标记，替换为预设文件中的标记。\n已自动备份原配置文件。",
                "确认替换", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes) return;

            try
            {
                // 备份
                string backupPath = _configFilePath + ".backup";
                File.Copy(_configFilePath, backupPath, true);

                UpdateConfigMarkers(_configFilePath, _previewContent, false);

                int newCount = GetCurrentMarkerCount(_configFilePath);
                txtCurrentMarkers.Text = $"当前标记数量：{newCount} 个";
                txtMarkerStatus.Text = $"✓ 替换成功！当前标记数量：{newCount} 个";
                txtMarkerStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50));

                MessageBox.Show($"替换预设成功！\n\n新标记数量：{newCount} 个\n已备份原配置\n\n请重启游戏查看效果。",
                    "成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"替换预设失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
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
