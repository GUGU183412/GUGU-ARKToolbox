using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;

namespace GuguToolbox
{
    public partial class MainWindow
    {
        private PatchVariant[] _known = new PatchVariant[0];
        private PatchVariant _installed;
        private bool _patchBusy;
        private bool _patchConflict;
        private PatchLibrary.PatchConflict _recoverable;
        private CancellationTokenSource _fetch;

        private void InitializePatches()
        {
            Closing += (s, e) =>
            {
                if (!_patchBusy) return;
                e.Cancel = true;
                if (_fetch != null) _fetch.Cancel();
                else MessageBox.Show("正在处理汉化文件，请完成后再关闭工具箱。", "汉化补丁");
            };
            if (string.IsNullOrEmpty(_gamePath))
            {
                _gamePath = DetectArkGamePath() ?? "";
                if (_gamePath.Length > 0) txtGamePath.Text = _gamePath;
            }
            ReloadPatches();
        }

        private bool _bindingPatch;
        private string SelectedVersion => (versionPicker.SelectedItem as ComboBoxItem)?.Tag as string;
        private PatchVariant SelectedPatch() => (fontPicker.SelectedItem as ComboBoxItem)?.Tag as PatchVariant;

        private static bool IsUpgrade(PatchVariant next, PatchVariant current) =>
            current != null && next != null && next.Edition == current.Edition && next.Font == current.Font &&
            new Version(next.Version) > new Version(current.Version);

        private void SelectCompatibleUpdate(PatchVariant preferred)
        {
            var current = _installed ?? preferred;
            var upgrade = _known.Where(p => IsUpgrade(p, current))
                .OrderByDescending(p => new Version(p.Version)).FirstOrDefault();
            BindVersions(upgrade ?? current);
        }

        private void BindVersions(PatchVariant preferred)
        {
            _bindingPatch = true;
            try
            {
                versionPicker.Items.Clear();
                foreach (var version in _known.Select(p => p.Version).Distinct())
                {
                    var item = new ComboBoxItem { Tag = version, Content = "V" + version +
                        (version == _known[0].Version ? "   ·   最新" : "") };
                    versionPicker.Items.Add(item);
                    if (version == preferred?.Version) versionPicker.SelectedItem = item;
                }
                if (versionPicker.SelectedIndex < 0 && versionPicker.HasItems) versionPicker.SelectedIndex = 0;
                BindEditions(preferred?.Edition, preferred?.Font);
            }
            finally { _bindingPatch = false; }
        }

        private void BindEditions(string edition, string font)
        {
            editionPicker.Items.Clear();
            foreach (var group in _known.Where(p => p.Version == SelectedVersion).GroupBy(p => p.Edition))
            {
                var item = new ComboBoxItem { Tag=group.Key, Content=group.First().EditionLabel };
                editionPicker.Items.Add(item);
                if (group.Key == edition) editionPicker.SelectedItem=item;
            }
            if (editionPicker.SelectedIndex < 0 && editionPicker.HasItems) editionPicker.SelectedIndex=0;
            BindFonts((editionPicker.SelectedItem as ComboBoxItem)?.Tag as string, font);
        }

        private void BindFonts(string edition, string font)
        {
            fontPicker.Items.Clear();
            foreach (var package in _known.Where(p => p.Version == SelectedVersion && p.Edition == edition))
            {
                var item = new ComboBoxItem { Content = package.FontLabel, Tag = package };
                fontPicker.Items.Add(item);
                if (package.Font == font) fontPicker.SelectedItem = item;
            }
            if (fontPicker.SelectedIndex < 0 && fontPicker.HasItems) fontPicker.SelectedIndex = 0;
        }

        private void VersionPicker_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_bindingPatch || _patchBusy) return;
            var old = SelectedPatch();
            _bindingPatch = true;
            try { BindEditions(old?.Edition, old?.Font); }
            finally { _bindingPatch = false; }
            SelectionUpdated(old);
        }

        private void Edition_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_bindingPatch || _patchBusy) return;
            var old = SelectedPatch();
            _bindingPatch = true;
            try { BindFonts((editionPicker.SelectedItem as ComboBoxItem)?.Tag as string, old?.Font); }
            finally { _bindingPatch = false; }
            SelectionUpdated(old);
        }

        private void FontPicker_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_bindingPatch && !_patchBusy) SelectionUpdated(null);
        }

        private void SelectionUpdated(PatchVariant old)
        {
            if (localActions.Visibility == Visibility.Visible) ClearLocalSelection();
            ShowPatchOptions();
            var next = SelectedPatch();
            if (old != null && next != null && (old.Font != next.Font || (old.Version != next.Version && old.Edition != next.Edition)))
                txtPatchMessage.Text = "原组合不可用，已选 " + next.EditionLabel + " · " + next.FontLabel;
        }

        private void SetPatchBusy(bool busy)
        {
            _patchBusy = busy;
            patchPathPanel.IsEnabled = patchOptions.IsEnabled = manualPatchPanel.IsEnabled =
                localActions.IsEnabled = btnCheckPatch.IsEnabled = btnChooseDownloads.IsEnabled = !busy;
            btnApplyPatch.IsEnabled = btnRemovePatch.IsEnabled = false;
            if (!busy)
            {
                ShowPatchOptions(false);
                btnInstall.IsEnabled = !_patchConflict && _selectedPatchAnalysis?.IsValid == true && !string.IsNullOrEmpty(_gamePath);
            }
        }

        private void ShowPatchOptions(bool reset = true)
        {
            if (_patchBusy) return;
            var package = SelectedPatch();
            var needed = package == null ? new PatchAsset[0] : PatchParts.Required(package,_installed).ToArray();
            bool fallback = PatchCatalog.OfflineFallback(package,needed) != null;
            long download = fallback ? 0 : needed.Where(a=>!PatchCatalog.Available(a)).Sum(a=>a.Size);
            bool fontOnly = package?.Parts != null && needed.Length==1 && needed[0]==package.Parts.Typeface;
            btnChooseDownloads.IsEnabled = _known.Length > 0;
            bool current = package != null && package.Sha256 == _installed?.Sha256;
            btnApplyPatch.IsEnabled = !current && !_patchConflict && !string.IsNullOrEmpty(_gamePath) && package != null;
            btnRemovePatch.Content = _recoverable != null ? "恢复官方默认" : "卸载汉化";
            btnRemovePatch.IsEnabled = _installed != null || _recoverable != null;
            btnApplyPatch.Content = IsUpgrade(package, _installed) ? "更新至 V" + package.Version :
                current ? "已安装" : fontOnly ? (download>0 ? "下载并换字体" : "切换字体") :
                download>0 ? "下载并安装" : _installed == null ? "安装汉化" : "切换并安装";
            txtPatchVersion.Text = package == null ? "缺少版本清单" :
                $"V{package.Version}   ·   " + (current ? "当前版本" :
                    (fontOnly ? "仅字体   ·   " : "") + (fallback ? "复用本地整包" : download>0 ? $"需下载 {download/1048576.0:0.0} MiB" : "无需下载"));
            if (reset) txtPatchMessage.Text = Hint();
        }

        private void ClearLocal_Click(object sender, RoutedEventArgs e) => ClearLocalSelection();

        private void ClearLocalSelection()
        {
            _selectedPatchFile = "";
            _selectedPatchAnalysis = null;
            txtSelectedFile.Text = txtInstallStatus.Text = "";
            txtDropHint.Text = "选择或拖入汉化 ZIP";
            btnInstall.IsEnabled = false;
            localActions.Visibility = installProgressPanel.Visibility = Visibility.Collapsed;
            catalogActions.Visibility = Visibility.Visible;
            AnimateDropZone(false);
        }

        private string Hint()
        {
            if (_known.Length == 0) return "点击检查更新以获取版本清单。";
            if (_recoverable != null) return "切换汉化前，请退出游戏并点击「恢复官方默认」。";
            if (_patchConflict) return "请检查游戏目录和文件读取权限。";
            if (string.IsNullOrEmpty(_gamePath)) return "请先选择游戏目录。";
            var selected = SelectedPatch();
            if (IsUpgrade(selected, _installed))
                return $"可从 V{_installed.Version} 升级，保留名称显示和字体。";
            if (selected?.Parts != null && selected.Parts.Text.Sha256 == _installed?.Parts?.Text.Sha256 &&
                selected.Font != _installed.Font)
                return "退出游戏后切换字体，保留已安装的译文。";
            return _installed != null && selected?.Sha256 != _installed.Sha256
                ? "切换将替换当前汉化，请先退出游戏。" : "";
        }

        private async Task IdentifyAsync(bool selectInstalled)
        {
            _installed = null;
            _patchConflict = false;
            _recoverable = null;
            txtInstalled.ToolTip = null;
            txtInstalled.Text = "未选择游戏目录";
            if (string.IsNullOrEmpty(_gamePath)) return;
            txtInstalled.Text = "正在核对游戏文件…";
            try
            {
                PatchLibrary.PatchConflict conflict = null;
                _installed = await Task.Run(() => PatchLibrary.Scan(_gamePath,
                    PatchCatalog.History(PatchCatalog.Folder,PatchCatalog.Cache), out conflict));
                if (conflict != null)
                {
                    _recoverable = conflict;
                    _patchConflict = true;
                    txtInstalled.Text = conflict.IsLocal ? ("已安装本地汉化 " + conflict.LocalVersion).TrimEnd() :
                        conflict.Mixed ? "检测到 _P 和 _1_P 两组文件，可能发生冲突。请核对后恢复。" :
                        "检测到未收录或不完整的本地补丁。请核对文件后再恢复。";
                    txtInstalled.ToolTip = (conflict.LocalSource == null ? "" : conflict.LocalSource + "\n") +
                        string.Join("\n", conflict.Files);
                    return;
                }
                txtInstalled.Text = _installed == null ? "未安装 GUGU 汉化" :
                    $"已安装  V{_installed.Version}\n" + _installed.EditionLabel + "  ·  " + _installed.FontLabel;
                if (selectInstalled && _installed != null)
                {
                    BindVersions(_installed);
                }
            }
            catch (Exception ex)
            {
                _patchConflict = true;
                txtInstalled.Text = ex.Message;
            }
        }

        private async void ReloadPatches()
        {
            if (_patchBusy) return;
            SetPatchBusy(true);
            try
            {
                _known = await Task.Run(PatchCatalog.LoadOptions);
                var preferred = SelectedPatch();
                await IdentifyAsync(false);
                SelectCompatibleUpdate(preferred);
                txtPatchMessage.Text = Hint();
            }
            catch (Exception ex) { txtPatchMessage.Text = ex.Message; }
            finally { SetPatchBusy(false); }
        }

        private void CancelFetch_Click(object sender, RoutedEventArgs e) => _fetch?.Cancel();

        private async Task<string> DownloadAsync(PatchAsset package, CancellationToken token)
        {
            txtPatchMessage.Text = "正在校验或下载所选汉化包…";
            patchProgress.Value = 0;
            patchProgress.Visibility = Visibility.Visible;
            var progress = new Progress<int>(percent =>
            {
                if (_fetch == null || _fetch.Token != token) return;
                patchProgress.Value = percent;
                txtPatchMessage.Text = percent == 100 ? "正在校验下载文件…" : $"正在下载  {percent}%";
            });
            return await Task.Run(() => PatchCatalog.FetchAsync(package, progress, token), token);
        }

        private async Task FetchOrInstallAsync(bool install)
        {
            if (_patchBusy) return;
            SetPatchBusy(true);
            try
            {
                var package = SelectedPatch();
                if (install)
                {
                    if (package == null || _patchConflict || package.Sha256 == _installed?.Sha256) return;
                    PatchLibrary.RequireGameClosed();
                }
                _fetch = new CancellationTokenSource();
                var token = _fetch.Token;
                btnCancelFetch.Visibility = Visibility.Visible;
                btnApplyPatch.Visibility = Visibility.Collapsed;
                if (!install)
                {
                    txtPatchMessage.Text = "正在检查 GitHub 上的汉化版本…";
                    var latest = await PatchCatalog.CheckAsync(token);
                    int added = latest.Count(p => !_known.Any(k => k.File == p.File && k.Sha256 == p.Sha256));
                    _known = await Task.Run(PatchCatalog.LoadOptions);
                    await IdentifyAsync(false);
                    SelectCompatibleUpdate(package);
                    txtPatchMessage.Text = _patchConflict || IsUpgrade(SelectedPatch(), _installed) ? Hint() :
                        added > 0 ? $"发现 {added} 个新补丁，点击「选择下载」查看。" :
                        $"清单已更新，最新版本 V{_known[0].Version}。";
                    return;
                }
                var paths = new Dictionary<PatchAsset,string>();
                var needed = PatchParts.Required(package,_installed).ToArray();
                string fallback = await Task.Run(()=>PatchCatalog.OfflineFallback(package,needed),token);
                if (fallback == null)
                    foreach(var asset in needed)
                        paths[asset] = await DownloadAsync(asset, token);
                token.ThrowIfCancellationRequested();
                EndFetch();
                txtPatchMessage.Text = "正在校验并安装汉化，请勿关闭工具箱…";
                if (fallback != null)
                    await Task.Run(() => PatchLibrary.Change(_gamePath, _installed, package, fallback));
                else if (package.Parts != null)
                    await Task.Run(() => PatchLibrary.ChangeParts(_gamePath, _installed, package, asset=>paths[asset]));
                else
                    await Task.Run(() => PatchLibrary.Change(_gamePath, _installed, package, paths[package]));
                await IdentifyAsync(true);
                txtPatchMessage.Text = _installed?.Sha256 != package.Sha256 ? "安装后未能确认文件，请检查游戏目录。" : "安装完成，重新启动游戏后生效。";
            }
            catch (Exception) when (_fetch?.IsCancellationRequested == true) { txtPatchMessage.Text = "已取消。"; }
            catch (OperationCanceledException) { txtPatchMessage.Text = "连接超时，请重试或使用本地 ZIP。"; }
            catch (Exception ex) { txtPatchMessage.Text = "操作失败。" + ex.Message; }
            finally
            {
                EndFetch();
                SetPatchBusy(false);
            }
        }

        private void EndFetch()
        {
            _fetch?.Dispose();
            _fetch = null;
            btnCancelFetch.Visibility = patchProgress.Visibility = Visibility.Collapsed;
            btnApplyPatch.Visibility = Visibility.Visible;
        }

        private async void CheckPatches_Click(object sender, RoutedEventArgs e) => await FetchOrInstallAsync(false);
        private async void ApplyPatch_Click(object sender, RoutedEventArgs e) => await FetchOrInstallAsync(true);

        private async void RemovePatch_Click(object sender, RoutedEventArgs e)
        {
            if (_patchBusy) return;
            if (_recoverable != null)
            {
                await RestoreDefaultsAsync(_recoverable);
                return;
            }
            if (_installed == null) return;
            if (MessageBox.Show(this, "卸载 " + _installed.Label() + "？\n\n仅移除已核对的三个汉化文件，保留其他补丁和 DLL。",
                "卸载汉化", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            SetPatchBusy(true);
            try
            {
                txtPatchMessage.Text = "正在核对并移除汉化…";
                await Task.Run(() => PatchLibrary.Change(_gamePath, _installed, null, null));
                txtPatchMessage.Text = "已卸载 GUGU 汉化，其他文件保持原样。";
            }
            catch (Exception ex) { txtPatchMessage.Text = "卸载失败。" + ex.Message; }
            finally
            {
                await IdentifyAsync(false);
                SetPatchBusy(false);
            }
        }

        private async Task RestoreDefaultsAsync(PatchLibrary.PatchConflict conflict)
        {
            var prompt = (conflict.IsLocal ? "将本地汉化移到备份目录并恢复官方默认？" :
                "请确认以下文件都属于要移走的汉化。若有其他补丁，请取消。") +
                "\n\n将以下文件从 Paks 移到备份目录，其他文件保持不变。\n\n" +
                string.Join("\n", conflict.Files) + "\n\n备份目录\n" +
                Path.Combine(conflict.Game, "ShooterGame", "GUGU-Backups");
            if (MessageBox.Show(this, prompt, "恢复官方默认", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            SetPatchBusy(true);
            try
            {
                txtInstalled.Text = "正在核对并备份同名补丁…";
                var backup = await Task.Run(() => PatchLibrary.RestoreDefaults(conflict));
                await IdentifyAsync(false);
                if (!_patchConflict && _installed == null)
                {
                    txtInstalled.Text = "已恢复官方默认，旧文件已备份。";
                    txtInstalled.ToolTip = backup;
                    txtPatchMessage.Text = "现在可以安装所选汉化。";
                }
                else txtPatchMessage.Text = Hint();
            }
            catch (Exception ex)
            {
                await IdentifyAsync(false);
                txtPatchMessage.Text = Hint();
                MessageBox.Show(this, ex.Message, "恢复失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { SetPatchBusy(false); }
        }
    }
}
