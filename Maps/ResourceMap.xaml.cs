using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace GuguToolbox.Controls
{
    public partial class ResourceMap : UserControl
    {
        private MapCache cache;
        private MapData data;
        private string SizeText => Math.Ceiling(MapManifest.Size / 1024.0) + " KB";

        public ResourceMap()
        {
            InitializeComponent();
            chart.Status += s => {
                gps.Text = s ?? "资源分布  ·  " + chart.Zoom.ToString("0.#") + "×";
                plus.IsEnabled = chart.Zoom < 32;
                minus.IsEnabled = chart.Zoom > 1;
            };
            chart.Selected += ShowSelection;
        }

        private async void Map_Loaded(object sender, RoutedEventArgs e)
        {
            if (cache != null) return;
            try
            {
                cache = MapCache.Create();
                summary.Text = $"{MapManifest.Kinds} 类资源   ·   {MapManifest.Areas} 个采集区   ·   可离线查看";
                if (cache.Exists) await LoadMap(false);
                else ShowOffer();
            }
            catch (Exception)
            {
                getMap.IsEnabled = false;
                hint.Text = "无法读取地图源，请检查目录权限。";
            }
        }

        private void ShowOffer(string message = null)
        {
            intro.Visibility = Visibility.Visible;
            viewer.Visibility = Visibility.Collapsed;
            getMap.IsEnabled = true;
            getMap.Content = (cache.Local ? "加载本地地图" : "下载地图") + "  ·  " + SizeText;
            hint.Text = message ?? (cache.Local ? "使用本地地图包，加载后可离线查看" : "首次下载后保存在本机，可随时移除");
        }

        private async void Get_Click(object sender, RoutedEventArgs e) => await LoadMap(true);

        private async Task LoadMap(bool fetch)
        {
            getMap.IsEnabled = false;
            getMap.Content = fetch && !cache.Local ? "正在下载…" : "正在加载…";
            hint.Text = "";
            try
            {
                var map = fetch ? await Task.Run(() => cache.Fetch()) : await Task.Run(() => cache.Open());
                var image = new BitmapImage();
                using (var stream = new MemoryStream(map.Chart))
                {
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                }
                image.Freeze();
                data = map;
                chart.SetChart(image);
                filters.Children.Clear();
                foreach (var group in map.Areas.GroupBy(a => a.Name))
                {
                    var row = new DockPanel { Margin = new Thickness(0,0,8,0) };
                    var dot = new Ellipse { Width=10, Height=10, Margin=new Thickness(0,0,8,0),
                        Fill=(Brush)new BrushConverter().ConvertFromString(group.First().Color) };
                    row.Children.Add(dot);
                    var count = new TextBlock { Text=group.Count().ToString() };
                    count.SetResourceReference(ForegroundProperty,"ArkTextSecondaryBrush");
                    DockPanel.SetDock(count,Dock.Right);
                    row.Children.Add(count);
                    row.Children.Add(new TextBlock { Text=group.Key });
                    var box = new CheckBox { Content=row, Tag=group.Key, Height=23, IsChecked=true };
                    System.Windows.Automation.AutomationProperties.SetName(box,group.Key);
                    box.Click += (s,e) => RefreshAreas();
                    filters.Children.Add(box);
                }
                search.Clear();
                RefreshAreas();
                intro.Visibility = Visibility.Collapsed;
                viewer.Visibility = Visibility.Visible;
            }
            catch (Exception error)
            {
                string message = error is InvalidDataException ? error.Message :
                    !fetch ? "无法读取缓存" : cache.Local ? "无法加载本地地图包" : "下载失败，请检查网络和磁盘空间";
                ShowOffer(message + "，请重试。");
            }
        }

        private void ShowSelection(ResourceArea area)
        {
            copy.IsEnabled = area != null;
            copy.Content = "复制坐标";
            detail.Text = area == null ? "点击数字放大，选择彩色圆点查看坐标" :
                string.Format("{0}   ·   纬度 {1:F1}   经度 {2:F1}",area.Name,area.Lat,area.Lon);
        }

        private void RefreshAreas()
        {
            if (data == null) return;
            var boxes = filters.Children.OfType<CheckBox>().ToList();
            string term = search.Text.Trim();
            foreach (var box in boxes)
                box.Visibility = ((string)box.Tag).Contains(term) ? Visibility.Visible : Visibility.Collapsed;
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            bool noResults = !boxes.Any(b => b.Visibility==Visibility.Visible);
            empty.Visibility = noResults ? Visibility.Visible : Visibility.Collapsed;
            var selected = boxes.Where(b=>b.Visibility==Visibility.Visible && b.IsChecked==true)
                .Select(b=>(string)b.Tag).ToList();
            var points = data.Areas.Where(a=>selected.Contains(a.Name)).ToList();
            total.Text = points.Count + " 个采集区";
            chart.Filter(points);
            chart.Reset();
            ShowSelection(chart.Current);
            if (points.Count == 0) detail.Text = noResults ? "试试其他资源名称" : "请勾选要查看的资源";
        }

        private void Search_Changed(object sender, TextChangedEventArgs e) => RefreshAreas();

        private void Bulk_Click(object sender, RoutedEventArgs e)
        {
            foreach (var box in filters.Children.OfType<CheckBox>().Where(b=>b.Visibility==Visibility.Visible))
                box.IsChecked = sender != clear;
            RefreshAreas();
        }

        private void Zoom_Click(object sender, RoutedEventArgs e)
        {
            if (sender==plus || sender==minus) chart.Magnify(sender==plus ? 1.6 : 1/1.6);
            else chart.Reset();
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            if (chart.Current == null) return;
            try { Clipboard.SetText(chart.Current.Coordinates); copy.Content = "已复制"; }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Content = "复制失败"; }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(Window.GetWindow(this), "移除龙之国度地图缓存？游戏标记不受影响。", "资源地图",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            try { cache.Remove(); }
            catch (Exception) { detail.Text = "移除失败，请检查目录权限。"; return; }
            data = null;
            chart.SetChart(null);
            filters.Children.Clear();
            ShowOffer();
        }
    }
}
