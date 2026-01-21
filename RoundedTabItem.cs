using System.Windows;
using System.Windows.Controls;

namespace GuguToolbox.Controls
{
    /// <summary>
    /// 支持圆角设置的自定义 TabItem 控件
    /// </summary>
    public class RoundedTabItem : TabItem
    {
        static RoundedTabItem()
        {
            // 注册默认样式
            DefaultStyleKeyProperty.OverrideMetadata(
                typeof(RoundedTabItem),
                new FrameworkPropertyMetadata(typeof(RoundedTabItem)));
        }

        /// <summary>
        /// 圆角半径依赖属性
        /// </summary>
        public static readonly DependencyProperty CornerRadiusProperty =
            DependencyProperty.Register(
                "CornerRadius",
                typeof(CornerRadius),
                typeof(RoundedTabItem),
                new PropertyMetadata(new CornerRadius(5, 5, 0, 0)));

        /// <summary>
        /// 获取或设置 TabItem 的圆角半径
        /// </summary>
        public CornerRadius CornerRadius
        {
            get { return (CornerRadius)GetValue(CornerRadiusProperty); }
            set { SetValue(CornerRadiusProperty, value); }
        }

        /// <summary>
        /// 选中时的背景色依赖属性
        /// </summary>
        public static readonly DependencyProperty SelectedBackgroundProperty =
            DependencyProperty.Register(
                "SelectedBackground",
                typeof(System.Windows.Media.Brush),
                typeof(RoundedTabItem),
                new PropertyMetadata(System.Windows.Media.Brushes.White));

        /// <summary>
        /// 获取或设置选中时的背景色
        /// </summary>
        public System.Windows.Media.Brush SelectedBackground
        {
            get { return (System.Windows.Media.Brush)GetValue(SelectedBackgroundProperty); }
            set { SetValue(SelectedBackgroundProperty, value); }
        }

        /// <summary>
        /// 未选中时的背景色依赖属性
        /// </summary>
        public static readonly DependencyProperty UnselectedBackgroundProperty =
            DependencyProperty.Register(
                "UnselectedBackground",
                typeof(System.Windows.Media.Brush),
                typeof(RoundedTabItem),
                new PropertyMetadata(new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(240, 240, 240))));

        /// <summary>
        /// 获取或设置未选中时的背景色
        /// </summary>
        public System.Windows.Media.Brush UnselectedBackground
        {
            get { return (System.Windows.Media.Brush)GetValue(UnselectedBackgroundProperty); }
            set { SetValue(UnselectedBackgroundProperty, value); }
        }
    }
}
