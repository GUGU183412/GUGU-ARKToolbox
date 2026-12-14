using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace GuguToolbox
{
    public partial class MainWindow
    {
        private readonly Dictionary<CheckBox,TextBlock> _downloadStates = new Dictionary<CheckBox,TextBlock>();

        private static TextBlock DownloadCell(Grid grid, int column, string text)
        {
            var label = new TextBlock { Text=text, ToolTip=text, VerticalAlignment=VerticalAlignment.Center,
                TextTrimming=TextTrimming.CharacterEllipsis, FontSize=12.5, Margin=new Thickness(0,0,6,0) };
            Grid.SetColumn(label,column);
            grid.Children.Add(label);
            return label;
        }

        private void ChooseDownloads_Click(object sender, RoutedEventArgs e)
        {
            if (_patchBusy) return;
            var selected = SelectedPatch();
            if (selected == null) return;
            downloadRows.Children.Clear();
            _downloadStates.Clear();
            var needed = PatchParts.Required(selected,_installed).ToArray();
            var wanted = new HashSet<string>(needed.Select(a=>a.Sha256));
            if (PatchCatalog.OfflineFallback(selected,needed)!=null) wanted.Clear();
            var choices = _known.SelectMany(p => PatchParts.Required(p,null).Select(asset=>new { p, asset }))
                .GroupBy(x=>x.asset.Sha256).OrderBy(g=>g.First().asset == g.First().p.Parts?.Typeface ? 2 :
                    g.First().asset == g.First().p.Parts?.Text ? 1 : 0);
            foreach (var group in choices)
            {
                var package = group.First().asset;
                var variant = group.First().p;
                var versions = group.Select(x=>x.p.Version).Distinct().ToArray();
                bool font = package == variant.Parts?.Typeface;
                bool text = package == variant.Parts?.Text;
                string kind = font ? "游戏字体" : text ? "名称显示" : variant.Parts == null ? "完整补丁" : "公共资源";
                string name = font ? variant.FontLabel : text ? variant.EditionLabel :
                    variant.Parts == null ? variant.EditionLabel+" · "+variant.FontLabel : "汉化基础文件";
                var row = new Grid { Margin=new Thickness(10,0,0,0) };
                foreach(double ratio in new[] {1.1,1.3,1.8})
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(ratio,GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(90) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(74) });
                DownloadCell(row,0,versions.Length==1 ? "V"+versions[0] : "多版本通用").ToolTip=string.Join(" / ",versions);
                DownloadCell(row,1,kind);
                DownloadCell(row,2,name);
                DownloadCell(row,3,$"{package.Size/1048576.0:0.0} MiB");
                var state = DownloadCell(row,4,"");
                var box = new CheckBox { Tag=package, Content=row, Height=46, IsChecked=wanted.Contains(package.Sha256) && !PatchCatalog.Available(package) };
                AutomationProperties.SetName(box, kind+" "+name);
                box.Click += (s,args) => UpdateBatchSelection();
                _downloadStates.Add(box,state);
                var border = new Border { Child=box, BorderThickness=new Thickness(0,1,0,0) };
                border.SetResourceReference(Border.BorderBrushProperty, "ArkBorderBrush");
                downloadRows.Children.Add(border);
            }
            downloadRows.SizeChanged -= AlignDownloadColumns;
            downloadRows.SizeChanged += AlignDownloadColumns;
            patchHome.Visibility = Visibility.Collapsed;
            downloadPanel.Visibility = Visibility.Visible;
            UpdateBatchSelection();
        }

        private void AlignDownloadColumns(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged) downloadHeader.Width = e.NewSize.Width;
        }

        private void DownloadBack_Click(object sender, RoutedEventArgs e)
        {
            if (_patchBusy) return;
            downloadPanel.Visibility = Visibility.Collapsed;
            patchHome.Visibility = Visibility.Visible;
            ShowPatchOptions();
        }

        private void SelectAllPatches_Click(object sender, RoutedEventArgs e)
        {
            foreach(var box in _downloadStates.Keys) box.IsChecked = selectAllPatches.IsChecked;
            UpdateBatchSelection();
        }

        private void UpdateBatchSelection()
        {
            int count = 0;
            long size = 0;
            foreach (var entry in _downloadStates)
            {
                var package = (PatchAsset)entry.Key.Tag;
                bool ready = PatchCatalog.Available(package);
                bool installed = _installed!=null && PatchParts.Required(_installed,null).Any(a=>a.Sha256==package.Sha256);
                entry.Value.Text = installed ? (ready ? "已安装" : "仅已安装") : ready ? "本地可用" : "未下载";
                entry.Value.ToolTip = ready ? "本机已有文件" : "本机无离线包";
                entry.Value.SetResourceReference(ForegroundProperty,ready ? "ArkSelectedTextBrush" : "ArkTextSecondaryBrush");
                if (entry.Key.IsChecked != true) continue;
                count++;
                if (!ready) size+=package.Size;
            }
            selectAllPatches.IsChecked = count == _downloadStates.Count;
            btnDownloadSelected.IsEnabled = count > 0;
            btnDownloadSelected.Content = count>0 && size==0 ? "校验所选" : "下载所选";
            batchSummary.Text = $"已选 {count} 个   ·   预计下载 {size/1048576.0:0.0} MiB";
            batchMessage.Text = count>0 && size==0 ? "所选补丁均在本机，校验失败时会重新下载。" : "";
        }

        private async void DownloadSelected_Click(object sender, RoutedEventArgs e)
        {
            if (_patchBusy) return;
            var selected = _downloadStates.Keys.Where(c=>c.IsChecked==true).Select(c=>(PatchAsset)c.Tag).ToArray();
            if (selected.Length==0) return;
            SetPatchBusy(true);
            btnDownloadBack.IsEnabled = selectAllPatches.IsEnabled = downloadRows.IsEnabled = false;
            btnDownloadSelected.Visibility = Visibility.Collapsed;
            btnCancelBatch.Visibility = batchProgress.Visibility = Visibility.Visible;
            _fetch = new CancellationTokenSource();
            var token = _fetch.Token;
            int completed=0;
            string result;
            try
            {
                foreach (var package in selected)
                {
                    token.ThrowIfCancellationRequested();
                    int index = completed;
                    var entry = _downloadStates.First(pair=>pair.Key.Tag==package);
                    batchSummary.Text = $"正在处理 {index+1} / {selected.Length}   ·   {AutomationProperties.GetName(entry.Key)}";
                    batchMessage.Text = "核对本机文件…";
                    batchProgress.Value=0;
                    var progress = new Progress<int>(percent => {
                        if (_fetch?.Token != token || index!=completed) return;
                        batchProgress.Value=percent;
                        batchMessage.Text=percent==100 ? "正在校验下载文件…" : $"正在下载 {percent}%";
                    });
                    await Task.Run(() => PatchCatalog.FetchAsync(package,progress,token),token);
                    completed++;
                    entry.Key.IsChecked=false;
                    entry.Value.Text="校验通过";
                }
                if (completed == 1)
                {
                    var current = SelectedPatch();
                    var match = _known.Where(p=>PatchParts.Required(p,null).Any(a=>a.Sha256==selected[0].Sha256))
                        .OrderByDescending(p=>p.Version==current.Version)
                        .ThenByDescending(p=>p.Edition==current.Edition)
                        .ThenByDescending(p=>p.Font==current.Font).First();
                    BindVersions(match);
                }
                result = $"{completed} 个文件已就绪。返回安装页即可选择使用。";
            }
            catch (Exception) when (token.IsCancellationRequested) { result=$"已取消，保留已完成的 {completed} 个补丁。"; }
            catch (Exception ex) { result=$"已完成 {completed} 个，剩余项可重试。"+ex.Message; }
            finally
            {
                EndFetch();
                btnDownloadBack.IsEnabled = selectAllPatches.IsEnabled = downloadRows.IsEnabled = true;
                btnDownloadSelected.Visibility = Visibility.Visible;
                btnCancelBatch.Visibility = batchProgress.Visibility = Visibility.Collapsed;
                SetPatchBusy(false);
                UpdateBatchSelection();
            }
            batchMessage.Text=result;
        }
    }
}
