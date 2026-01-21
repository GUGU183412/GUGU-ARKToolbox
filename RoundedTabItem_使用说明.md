# RoundedTabItem 自定义控件使用说明

## 概述

`RoundedTabItem` 是一个自定义的 WPF TabItem 控件，支持灵活的圆角配置和样式定制。

## 功能特性

### 1. 可配置的圆角半径
- 支持独立设置四个角的圆角半径
- 默认值：`5,5,0,0`（上左、上右圆角，下方直角）

### 2. 可定制的背景色
- `SelectedBackground`：选中时的背景色（默认：白色）
- `UnselectedBackground`：未选中时的背景色（默认：#FFF0F0F0）

### 3. 自动状态管理
- 选中状态：蓝色文字、粗体、白色背景
- 未选中状态：灰色文字、普通字体、浅灰背景

## 使用方法

### 基础用法

```xml
<Window xmlns:local="clr-namespace:GUGU_Toolbox">
    <TabControl>
        <local:RoundedTabItem Header="标签1" />
    </TabControl>
</Window>
```

### 自定义圆角

```xml
<!-- 上方圆角 -->
<local:RoundedTabItem Header="环境设置" 
                     CornerRadius="5,5,0,0" />

<!-- 全圆角 -->
<local:RoundedTabItem Header="设置" 
                     CornerRadius="8" />

<!-- 左侧圆角 -->
<local:RoundedTabItem Header="关于" 
                     CornerRadius="10,0,0,10" />

<!-- 不同圆角半径 -->
<local:RoundedTabItem Header="高级" 
                     CornerRadius="15,5,5,15" />
```

### 自定义背景色

```xml
<local:RoundedTabItem Header="特殊标签"
                     CornerRadius="5,5,0,0"
                     SelectedBackground="#FF4A9EFF"
                     UnselectedBackground="#FFE0E0E0" />
```

### 完整示例

```xml
<TabControl>
    <!-- 标准样式 -->
    <local:RoundedTabItem Header="环境设置" 
                         Height="32" 
                         Width="108"
                         CornerRadius="5,5,0,0" />
    
    <!-- 自定义样式 -->
    <local:RoundedTabItem Header="高级设置" 
                         Height="32" 
                         Width="120"
                         CornerRadius="8,8,0,0"
                         SelectedBackground="#FFFFE0E0"
                         UnselectedBackground="#FFF5F5F5" />
</TabControl>
```

## 依赖属性说明

### CornerRadius
- **类型**：`CornerRadius`
- **默认值**：`5,5,0,0`
- **说明**：控制 TabItem 的圆角半径，格式为 `左上,右上,右下,左下`

### SelectedBackground
- **类型**：`Brush`
- **默认值**：`White`
- **说明**：TabItem 被选中时的背景色

### UnselectedBackground
- **类型**：`Brush`
- **默认值**：`#FFF0F0F0`
- **说明**：TabItem 未被选中时的背景色

## 技术实现

### 1. 自定义控件类
```csharp
public class RoundedTabItem : TabItem
{
    // 依赖属性定义
    public static readonly DependencyProperty CornerRadiusProperty = ...;
    
    // 属性包装器
    public CornerRadius CornerRadius { get; set; }
}
```

### 2. 默认样式模板
位于 `Themes/Generic.xaml`：
```xml
<Style TargetType="{x:Type local:RoundedTabItem}">
    <Setter Property="Template">
        <Setter.Value>
            <ControlTemplate TargetType="{x:Type local:RoundedTabItem}">
                <Border CornerRadius="{TemplateBinding CornerRadius}" ...>
                    <!-- 内容 -->
                </Border>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>
```

## 优势

✅ **灵活性**：每个 TabItem 可以有不同的圆角配置  
✅ **可维护性**：样式集中管理，易于修改  
✅ **可扩展性**：可以轻松添加更多自定义属性  
✅ **类型安全**：编译时检查，避免运行时错误  
✅ **设计器支持**：在 Visual Studio 设计器中可见  

## 常见应用场景

1. **顶部标签**：`CornerRadius="5,5,0,0"`
2. **底部标签**：`CornerRadius="0,0,5,5"`
3. **左侧标签**：`CornerRadius="5,0,0,5"`
4. **右侧标签**：`CornerRadius="0,5,5,0"`
5. **独立卡片**：`CornerRadius="8"`

## 注意事项

1. 确保在 Window 或 UserControl 中添加命名空间引用：
   ```xml
   xmlns:local="clr-namespace:GUGU_Toolbox"
   ```

2. `Themes/Generic.xaml` 必须存在于项目中

3. 如果修改了默认样式，需要重新编译项目

## 版本历史

- **v1.0** (2025-10-26)
  - 初始版本
  - 支持圆角配置
  - 支持背景色定制
