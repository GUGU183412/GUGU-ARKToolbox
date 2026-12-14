using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace GuguToolbox
{
    public partial class MainWindow
    {
        private ResourceDictionary _nightPalette;
        private bool _darkTheme;
        private bool _changingEffects;
        private Dictionary<CheckBox, string> _commands;
        private Dictionary<RadioButton, CheckBox[]> _presets;

        private void ApplyTheme(bool dark)
        {
            var resources = Application.Current.Resources.MergedDictionaries;
            if (dark)
            {
                if (_nightPalette == null)
                    _nightPalette = new ResourceDictionary
                    {
                        Source = new Uri("/GuguToolbox;component/Themes/ArkDark.xaml", UriKind.Relative)
                    };
                if (!resources.Contains(_nightPalette)) resources.Add(_nightPalette);
            }
            else if (_nightPalette != null)
            {
                resources.Remove(_nightPalette);
            }

            _darkTheme = dark;
            themeLabel.Text = dark ? "浅色" : "深色";
            themeToggle.ToolTip = "切换到" + themeLabel.Text + "主题";
            AutomationProperties.SetName(themeToggle, (string)themeToggle.ToolTip);
            themeGlyph.Data = Geometry.Parse(dark
                ? "M12,7 A5,5 0 1 1 11.99,7 M12,1 V4 M12,20 V23 M1,12 H4 M20,12 H23 M4,4 L6,6 M18,18 L20,20 M4,20 L6,18 M18,6 L20,4"
                : "M20,15 A9,9 0 1 1 9,3 A9,9 0 0 0 20,15 Z");
        }

        private void ThemeToggle_Click(object sender, RoutedEventArgs e)
        {
            ApplyTheme(!_darkTheme);
            if (!SaveUserSettings())
                MessageBox.Show(this, "已切换主题，但无法保存到本地配置。", "工具箱设置");
        }

        private void InitializeEnvironment()
        {
            _commands = new Dictionary<CheckBox, string>
            {
                { chkRemoveSomeLight, "r.Lumen.DiffuseIndirect.Allow" },
                { chkCloseSomeTreeLight, "r.DistanceFieldShadowing" },
                { chkRemoveGroundGrass, "grass.SizeScale" },
                { chkRemoveVolumetricCloud, "r.VolumetricCloud" },
                { chkRemoveFog, "r.Fog" },
                { chkRemoveUnderwater, "r.VolumetricFog" },
                { chkRemoveWaterSurface, "r.Water.SingleLayer" },
                { chkRemoveWaterReflection, "r.Water.SingleLayer.Reflection" }
            };
            _presets = new Dictionary<RadioButton, CheckBox[]>
            {
                { balancedPreset, new[] { chkCloseSomeTreeLight, chkRemoveVolumetricCloud, chkRemoveUnderwater } },
                { performancePreset, _commands.Keys.ToArray() },
                { clearPreset, new[] { chkRemoveFog, chkRemoveUnderwater, chkRemoveVolumetricCloud, chkRemoveGroundGrass } },
                { waterPreset, new[] { chkRemoveUnderwater, chkRemoveWaterSurface, chkRemoveWaterReflection } }
            };
            foreach (var check in _commands.Keys)
            {
                check.Checked += EffectChanged;
                check.Unchecked += EffectChanged;
                AutomationProperties.SetName(check, "关闭" + check.Content);
                AutomationProperties.SetHelpText(check, (string)check.Tag);
            }
            foreach (var preset in _presets)
                preset.Key.ToolTip = "关闭" + string.Join("、", preset.Value.Select(box => box.Content));
        }

        private void EffectChanged(object sender, RoutedEventArgs e)
        {
            if (!_changingEffects) UpdateSelection();
        }

        private void UpdateSelection()
        {
            var selected = new HashSet<CheckBox>(_commands.Keys.Where(box => box.IsChecked == true));
            foreach (var box in _commands.Keys) box.ToolTip = EffectCommand(box);
            var match = _presets.FirstOrDefault(pair => selected.SetEquals(pair.Value)).Key;
            foreach (var preset in _presets.Keys) preset.IsChecked = preset == match;
            effectCount.Text = $"勾选关闭   {selected.Count} / {_commands.Count}";
            string name = match?.Content.ToString() ?? (selected.Count == 0 ? "全部开启" : "自定义");
            effectSummary.Text = "当前方案  ·  " + name;
            effectStatus.Text = "";
        }

        private void SetEffects(IEnumerable<CheckBox> selection)
        {
            var disabled = new HashSet<CheckBox>(selection);
            _changingEffects = true;
            try
            {
                foreach (var box in _commands.Keys) box.IsChecked = disabled.Contains(box);
            }
            finally { _changingEffects = false; }
            UpdateSelection();
        }

        private void SelectAllButton_Click(object sender, RoutedEventArgs e) => SetEffects(_commands.Keys);
        private void ClearAllButton_Click(object sender, RoutedEventArgs e) => SetEffects(new CheckBox[0]);

        private string EffectCommand(CheckBox box) => _commands[box] + (box.IsChecked == true ? " 0" : " 1");

        private string BuildEffectCommand() => string.Join("|", _commands.Keys.Select(EffectCommand));

        private async void CopyEffects_Click(object sender, RoutedEventArgs e) =>
            await ApplyEnvironmentAsync(copyOnly: true);

        private async void Preset_Click(object sender, RoutedEventArgs e)
        {
            SetEffects(_presets[(RadioButton)sender]);
            await ApplyEnvironmentAsync();
        }

        private async void ApplyButton_Click(object sender, RoutedEventArgs e) => await ApplyEnvironmentAsync();

        private async Task ApplyEnvironmentAsync(bool copyOnly = false)
        {
            if (!EnvironmentPanel.IsEnabled) return;
            EnvironmentPanel.IsEnabled = false;
            effectStatus.Text = copyOnly ? "正在复制指令…" : "正在粘贴环境指令…";
            try
            {
                string commands = BuildEffectCommand();
                if (copyOnly)
                {
                    await CopyCommandsAsync(commands, IntPtr.Zero);
                    effectStatus.Text = "已复制整行指令，在游戏控制台按 Ctrl+V 后回车。";
                    return;
                }
                bool sent = await SendCommandsToArkAsync(commands);
                effectStatus.Text = sent ? "已一次发送全部 8 项设置。" :
                    "未发送完成，请检查游戏窗口，或用「复制指令」手动粘贴。";
            }
            catch (TimeoutException ex) { effectStatus.Text = ex.Message; }
            catch (Exception ex) { effectStatus.Text = (copyOnly ? "复制失败，" : "发送失败，") + ex.Message; }
            finally { EnvironmentPanel.IsEnabled = true; }
        }
    }
}
