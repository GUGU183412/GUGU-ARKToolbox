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
                { chkRemoveWaterSurface, "r.Water.SingleLayer" },
                { chkRemoveUnderwater, "r.VolumetricFog" },
                { chkRemoveVolumetricCloud, "r.VolumetricCloud" },
                { chkRemoveWaterReflection, "r.Water.SingleLayer.Reflection" },
                { chkCloseSomeTreeLight, "r.DistanceFieldShadowing" },
                { chkRemoveGroundGrass, "grass.Enable" },
                { chkRemoveFog, "r.fog" }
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

        private string BuildEffectCommand()
        {
            return string.Join("|", _commands.Select(item => item.Value + (item.Key.IsChecked == true ? " 0" : " 1")));
        }

        private void CopyEffects_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(BuildEffectCommand());
                effectStatus.Text = "已复制 8 条指令，可粘贴到游戏控制台。";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                effectStatus.Text = "剪贴板正忙，请稍后重试。";
            }
        }

        private async void Preset_Click(object sender, RoutedEventArgs e)
        {
            SetEffects(_presets[(RadioButton)sender]);
            await ApplyEnvironmentAsync();
        }

        private async void ApplyButton_Click(object sender, RoutedEventArgs e) => await ApplyEnvironmentAsync();

        private async Task ApplyEnvironmentAsync()
        {
            if (!EnvironmentPanel.IsEnabled) return;
            EnvironmentPanel.IsEnabled = false;
            effectStatus.Text = "正在发送环境设置…";
            try
            {
                bool sent = await SendCommandsToArkAsync(BuildEffectCommand());
                effectStatus.Text = sent ? "指令已发送。" :
                    "未连接到游戏，已保留勾选。";
            }
            catch (Exception ex) { effectStatus.Text = "发送失败，" + ex.Message; }
            finally { EnvironmentPanel.IsEnabled = true; }
        }
    }
}
