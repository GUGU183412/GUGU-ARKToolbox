using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace GuguToolbox
{
    public partial class MainWindow
    {
        private MarkerStore _markers;
        private string _previewTitle = "标记预览";

        private void MarkerMessage(string text, bool error = false)
        {
            txtMarkerStatus.Text = text;
            txtMarkerStatus.SetResourceReference(TextBlock.ForegroundProperty, error ? "ArkDangerBrush" : "ArkTextSecondaryBrush");
        }

        private void LoadMarkerConfig(string file)
        {
            try
            {
                var snapshot = MarkerStore.Load(file);
                _markers = snapshot;
                _configFilePath = file;
                txtConfigStatus.Text = Path.GetFileName(file);
                txtConfigStatus.ToolTip = file;
                txtCurrentMarkers.Text = $"游戏标记  ·  {snapshot.Count} 个  ·  重复 {snapshot.Duplicates} 个";
                btnDeduplicate.IsEnabled = snapshot.Duplicates > 0;
                markerFileActions.IsEnabled = snapshot.Count > 0;
                btnBackup.IsEnabled = btnHistory.IsEnabled = true;
                MarkerMessage("");
            }
            catch (Exception ex)
            {
                _markers = null;
                _configFilePath = "";
                txtConfigStatus.Text = "选择配置文件";
                txtConfigStatus.ToolTip = null;
                txtCurrentMarkers.Text = "尚未读取配置";
                btnDeduplicate.IsEnabled = markerFileActions.IsEnabled = btnBackup.IsEnabled = btnHistory.IsEnabled = false;
                MarkerMessage(ex.Message, true);
            }
            ShowMarkerPreview();
        }

        private void BtnDetectConfig_Click(object sender, RoutedEventArgs e)
        {
            string path = Path.Combine(_gamePath ?? "", "ShooterGame", "Saved", "Config", "Windows", "GameUserSettings.ini");
            if (string.IsNullOrEmpty(_gamePath) || !File.Exists(path)) path = DetectConfigFile();
            if (!string.IsNullOrEmpty(path)) LoadMarkerConfig(path);
            else MarkerMessage("未检测到游戏配置，请手动选择。", true);
        }

        private void SelectConfig_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择游戏配置文件",
                Filter = "游戏配置 (GameUserSettings.ini)|GameUserSettings.ini|配置文件 (*.ini)|*.ini",
                FileName = "GameUserSettings.ini"
            };
            if (dialog.ShowDialog(this) == true) LoadMarkerConfig(dialog.FileName);
        }

        private void ShowMarkerPreview()
        {
            backupPanel.Visibility = Visibility.Collapsed;
            previewHeading.Visibility = previewTable.Visibility = Visibility.Visible;
            bool valid = !string.IsNullOrEmpty(_previewContent);
            previewActionsGrid.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
            previewActionsGrid.IsEnabled = _markers != null;
            txtPreviewInfo.Text = _previewTitle;
            if (!valid || _markers == null) return;
            int skip = _markers.DuplicateImports(_previewContent, true);
            if (skip > 0) txtPreviewInfo.Text += $"  ·  追加跳过 {skip} 个";
            btnPreviewAdd.IsEnabled = skip < previewMarkerList.Children.Count;
        }

        private void CloseHistory_Click(object sender, RoutedEventArgs e) => ShowMarkerPreview();

        private void ShowHistory_Click(object sender, RoutedEventArgs e)
        {
            if (_markers == null) return;
            try
            {
                var items = _markers.History().ToList();
                backupList.ItemsSource = items;
                emptyHistory.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                previewHeading.Visibility = previewTable.Visibility = previewActionsGrid.Visibility = Visibility.Collapsed;
                backupPanel.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { MarkerMessage(ex.Message, true); }
        }

        private void BackupMarkers_Click(object sender, RoutedEventArgs e)
        {
            if (_markers == null) return;
            try
            {
                _markers.SaveBackup();
                MarkerMessage($"已备份 {_markers.Count} 个标记。");
                ShowHistory_Click(sender, e);
            }
            catch (Exception ex) { MarkerMessage(ex.Message, true); }
        }

        private void EditMarkers(Func<MarkerStore, bool> change, string message, string confirmation = null)
        {
            if (_markers == null) return;
            if (confirmation != null && MessageBox.Show(this, confirmation + "\n\n操作前会自动备份当前标记。",
                "地图标记", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            try
            {
                PatchLibrary.RequireGameClosed();
                var changed = change(_markers);
                LoadMarkerConfig(_configFilePath);
                if (_markers != null) MarkerMessage(changed ? message : "标记没有变化，无需写入。");
            }
            catch (Exception ex)
            {
                LoadMarkerConfig(_configFilePath);
                MarkerMessage(ex.Message, true);
            }
        }

        private void Deduplicate_Click(object sender, RoutedEventArgs e)
        {
            if (_markers == null || _markers.Duplicates == 0) return;
            EditMarkers(store => store.Deduplicate(), $"已去除 {_markers.Duplicates} 个重复标记，可从备份恢复。");
        }

        private void RestoreMarkers_Click(object sender, RoutedEventArgs e)
        {
            var item = (sender as Button)?.DataContext as MarkerStore.Backup;
            if (item == null || !item.Valid || _markers == null) return;
            EditMarkers(store => store.Restore(item), $"已恢复 {item.Count} 个标记。",
                $"恢复 {item.Created:yyyy-MM-dd HH:mm:ss} 的{item.Reason}？\n将用 {item.Count} 个标记替换当前 {_markers.Count} 个标记，其他设置保持不变。");
        }

        private void BtnClearAllMarkers_Click(object sender, RoutedEventArgs e)
        {
            if (_markers == null || _markers.Count == 0) return;
            EditMarkers(store => store.Clear(), "已清空标记，可从备份恢复。", $"确定清空全部 {_markers.Count} 个地图标记？");
        }

        private void BtnPreviewAdd_Click(object sender, RoutedEventArgs e)
        {
            if (_markers == null || string.IsNullOrEmpty(_previewContent)) return;
            int skip = _markers.DuplicateImports(_previewContent, true);
            EditMarkers(store => store.Import(_previewContent, true), $"已追加 {previewMarkerList.Children.Count - skip} 个，跳过 {skip} 个重复标记。");
        }

        private void BtnPreviewReplace_Click(object sender, RoutedEventArgs e)
        {
            if (_markers == null || string.IsNullOrEmpty(_previewContent)) return;
            int count = previewMarkerList.Children.Count - _markers.DuplicateImports(_previewContent, false);
            EditMarkers(store => store.Import(_previewContent, false), $"已替换为 {count} 个标记。",
                $"确定用预设中的 {count} 个不重复标记替换当前 {_markers.Count} 个标记？");
        }
    }
}
