using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ElevatedShortcut;

internal static class AppTheme
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

    public static bool IsDark()
    {
        try
        {
            return Convert.ToInt32(Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1)) == 0;
        }
        catch (System.Security.SecurityException) { return false; }
    }

    public static bool Apply(Window window)
    {
        bool isDark = IsDark();
        Apply(window, isDark);
        return isDark;
    }

    public static void Apply(Window window, bool isDark)
    {
        string[] keys =
        {
            "Canvas", "Rail", "Surface", "SurfaceAlt", "SurfaceHover",
            "Ink", "Muted",
            "Accent", "AccentHover", "AccentSoft", "OnAccent",
            "Line", "LineStrong", "Selection",
            "Danger", "DangerSoft", "DangerHover", "DangerLine",
            "Good", "GoodSoft", "GoodLine",
            "Warn", "WarnSoft", "WarnLine",
            "ScrollThumb", "ScrollThumbHover"
        };

        string[] colors = isDark
            ? new[]
            {
                "#11141B", "#161A23", "#1C212C", "#151922", "#252C3B",
                "#F0F4FA", "#94A3B8",
                "#60A5FA", "#7BB7FC", "#1B2E4B", "#0B172A",
                "#2A3242", "#3A4559", "#1E3250",
                "#F87171", "#331B21", "#44222A", "#5B2B33",
                "#34D399", "#143028", "#225343",
                "#FBBF24", "#332814", "#57431F",
                "#3B4559", "#55647F"
            }
            : new[]
            {
                "#F4F6FA", "#ECF0F7", "#FFFFFF", "#F7F9FC", "#EEF3FA",
                "#141E2E", "#5A6B82",
                "#1565D8", "#0F53B8", "#E6F0FF", "#FFFFFF",
                "#DCE3EE", "#C2CEDF", "#EBF3FF",
                "#C62828", "#FDECEC", "#FBDADA", "#F3C3C3",
                "#0D7A52", "#E4F6EE", "#B7E4CF",
                "#B45309", "#FEF3C7", "#F6D98B",
                "#C7D2E2", "#9FB0C8"
            };

        Brush[] contrast =
        {
            SystemColors.WindowBrush, SystemColors.ControlBrush, SystemColors.WindowBrush, SystemColors.ControlBrush, SystemColors.ControlLightBrush,
            SystemColors.WindowTextBrush, SystemColors.WindowTextBrush,
            SystemColors.HighlightBrush, SystemColors.HighlightBrush, SystemColors.ControlBrush, SystemColors.HighlightTextBrush,
            SystemColors.WindowTextBrush, SystemColors.WindowTextBrush, SystemColors.ControlBrush,
            SystemColors.WindowTextBrush, SystemColors.ControlBrush, SystemColors.ControlLightBrush, SystemColors.WindowTextBrush,
            SystemColors.WindowTextBrush, SystemColors.ControlBrush, SystemColors.WindowTextBrush,
            SystemColors.WindowTextBrush, SystemColors.ControlBrush, SystemColors.WindowTextBrush,
            SystemColors.ControlDarkBrush, SystemColors.WindowTextBrush
        };

        for (int i = 0; i < keys.Length; i++)
        {
            window.Resources[keys[i]] = SystemParameters.HighContrast
                ? contrast[i]
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
        }
    }

    public static void ApplyChrome(Window window, bool isDark)
    {
        if (!isDark || SystemParameters.HighContrast) return;
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == 0) return;
            int enabled = 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));
        }
        catch { }
    }

    public static ImageSource AppLogo(int preferredSize = 32)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico");
        if (stream == null) return null;
        var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames.OrderBy(f => Math.Abs(f.PixelWidth - preferredSize)).First();
        frame.Freeze();
        return frame;
    }
}

internal enum DialogTone { Accent, Warn, Danger }

internal sealed class DialogField
{
    public string Label { get; init; }
    public string Value { get; init; }
    public bool Monospace { get; init; } = true;
}

internal sealed class DialogAppPreview
{
    public string Name { get; init; }
    public string Target { get; init; }
    public string ModeLabel { get; init; }
    public bool HighlightWarn { get; init; }
}

internal sealed class DialogSpec
{
    public string WindowTitle { get; init; } = "ElevatedShortcut";
    public string Title { get; init; }
    public string Subtitle { get; init; }
    public string Glyph { get; init; } = "\uE71B";
    public DialogTone Tone { get; init; } = DialogTone.Accent;
    public DialogAppPreview App { get; init; }
    public IReadOnlyList<DialogAppPreview> Apps { get; init; }
    public IReadOnlyList<DialogField> Fields { get; init; }
    public string Callout { get; init; }
    public DialogTone CalloutTone { get; init; } = DialogTone.Warn;
    public string Note { get; init; }
    public string ConfirmText { get; init; } = "确认";
    public string CancelText { get; init; } = "取消";
    public bool ShowCancel { get; init; } = true;
    public bool DefaultCancel { get; init; } = true;
}

internal static class FluentDialog
{
    public static bool Confirm(Window owner, DialogSpec spec)
    {
        var dialog = Build(owner, spec);
        return dialog.ShowDialog() == true;
    }

    public static void Alert(Window owner, string title, string message, DialogTone tone = DialogTone.Danger)
    {
        var dialog = Build(owner, new DialogSpec
        {
            Title = title,
            Subtitle = message,
            Glyph = tone == DialogTone.Danger ? "\uE783" : "\uE946",
            Tone = tone,
            ConfirmText = "知道了",
            ShowCancel = false,
            DefaultCancel = false
        });
        dialog.ShowDialog();
    }

    internal static Window Build(Window owner, DialogSpec spec, bool? forceDark = null)
    {
        var window = new Window
        {
            Title = spec.WindowTitle,
            Width = spec.Apps is { Count: > 1 } ? 540 : 490,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.SingleBorderWindow,
            ShowInTaskbar = owner == null,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = 13.5,
            Icon = AppTheme.AppLogo(32)
        };
        if (owner != null) window.Owner = owner;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(window, TextRenderingMode.ClearType);

        bool dark = forceDark ?? AppTheme.IsDark();
        AppTheme.Apply(window, dark);
        window.SetResourceReference(Control.BackgroundProperty, "Surface");
        window.SetResourceReference(Control.ForegroundProperty, "Ink");
        window.SourceInitialized += (s, e) => AppTheme.ApplyChrome(window, dark);

        var root = new StackPanel();
        root.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Ink");

        // Top Body Area
        var body = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        body.Children.Add(BuildHeader(spec));

        if (spec.App != null || (spec.Fields != null && spec.Fields.Count > 0))
            body.Children.Add(BuildDetailCard(spec));

        if (spec.Apps is { Count: > 0 })
            body.Children.Add(BuildAppsList(spec.Apps));

        if (!string.IsNullOrWhiteSpace(spec.Callout))
            body.Children.Add(BuildCallout(spec.Callout, spec.CalloutTone));

        if (!string.IsNullOrWhiteSpace(spec.Note))
        {
            var note = new TextBlock
            {
                Text = spec.Note,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
                LineHeight = 18
            };
            note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            body.Children.Add(note);
        }

        root.Children.Add(body);

        // Bottom Footer Action Strip
        var footer = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(22, 13, 22, 14)
        };
        footer.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");
        footer.SetResourceReference(Border.BorderBrushProperty, "Line");

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        Button cancelBtn = null;
        if (spec.ShowCancel)
        {
            cancelBtn = CreateButton(spec.CancelText, "Surface", "Ink", "Line", "SurfaceHover", "LineStrong", bold: false);
            cancelBtn.MinWidth = 84;
            cancelBtn.Margin = new Thickness(0, 0, 10, 0);
            cancelBtn.IsCancel = true;
            cancelBtn.Click += (s, e) => { window.DialogResult = false; window.Close(); };
            buttons.Children.Add(cancelBtn);
        }

        var confirmBtn = spec.Tone == DialogTone.Danger
            ? CreateButton(spec.ConfirmText, "DangerSoft", "Danger", "DangerLine", "DangerHover", "Danger", bold: true)
            : CreateButton(spec.ConfirmText, "Accent", "OnAccent", "Accent", "AccentHover", "AccentHover", bold: true);
        confirmBtn.MinWidth = 98;
        confirmBtn.IsDefault = !spec.DefaultCancel || !spec.ShowCancel;
        confirmBtn.Click += (s, e) => { window.DialogResult = true; window.Close(); };
        buttons.Children.Add(confirmBtn);

        if (spec.DefaultCancel && cancelBtn != null)
            window.Loaded += (s, e) => cancelBtn.Focus();
        else
            window.Loaded += (s, e) => confirmBtn.Focus();

        footer.Child = buttons;
        root.Children.Add(footer);

        window.Content = root;
        return window;
    }

    private static UIElement BuildHeader(DialogSpec spec)
    {
        var panel = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };

        (string bgKey, string fgKey) = ToneKeys(spec.Tone);
        var iconBox = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(11),
            Margin = new Thickness(0, 0, 13, 0),
            VerticalAlignment = VerticalAlignment.Top
        };
        iconBox.SetResourceReference(Border.BackgroundProperty, bgKey);

        ImageSource appIcon = spec.App != null ? ShellIcon.Get(spec.App.Target) : null;
        if (appIcon != null)
        {
            iconBox.BorderThickness = new Thickness(1);
            iconBox.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");
            iconBox.SetResourceReference(Border.BorderBrushProperty, "Line");
            var img = new Image { Source = appIcon, Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            iconBox.Child = img;
        }
        else
        {
            var glyph = new TextBlock
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Text = spec.Glyph,
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
            iconBox.Child = glyph;
        }
        DockPanel.SetDock(iconBox, Dock.Left);
        panel.Children.Add(iconBox);

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock
        {
            Text = spec.Title,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        titles.Children.Add(title);

        if (!string.IsNullOrWhiteSpace(spec.Subtitle))
        {
            var sub = new TextBlock
            {
                Text = spec.Subtitle,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                LineHeight = 19
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            titles.Children.Add(sub);
        }

        panel.Children.Add(titles);
        return panel;
    }

    private static UIElement BuildDetailCard(DialogSpec spec)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 2, 0, 0)
        };
        card.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");

        var stack = new StackPanel();

        if (spec.App != null)
        {
            var headerRow = new DockPanel { Margin = new Thickness(0, 0, 0, spec.Fields is { Count: > 0 } ? 10 : 0) };
            if (!string.IsNullOrWhiteSpace(spec.App.ModeLabel))
            {
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 2, 8, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };
                pill.SetResourceReference(Border.BackgroundProperty, spec.App.HighlightWarn ? "WarnSoft" : "AccentSoft");
                var pillText = new TextBlock
                {
                    Text = spec.App.ModeLabel,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold
                };
                pillText.SetResourceReference(TextBlock.ForegroundProperty, spec.App.HighlightWarn ? "Warn" : "Accent");
                pill.Child = pillText;
                DockPanel.SetDock(pill, Dock.Right);
                headerRow.Children.Add(pill);
            }

            var nameBlock = new TextBlock
            {
                Text = spec.App.Name,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            headerRow.Children.Add(nameBlock);
            stack.Children.Add(headerRow);

            if (spec.Fields is { Count: > 0 })
            {
                var sep = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 10) };
                sep.SetResourceReference(Border.BackgroundProperty, "Line");
                stack.Children.Add(sep);
            }
        }

        if (spec.Fields != null)
        {
            for (int i = 0; i < spec.Fields.Count; i++)
            {
                var field = spec.Fields[i];
                var row = new Grid { Margin = new Thickness(0, 0, 0, i == spec.Fields.Count - 1 ? 0 : 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var lbl = new TextBlock
                {
                    Text = field.Label,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 1, 8, 0)
                };
                lbl.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                Grid.SetColumn(lbl, 0);

                var val = new TextBlock
                {
                    Text = field.Value,
                    FontSize = 12,
                    FontFamily = field.Monospace ? new FontFamily("Consolas, Microsoft YaHei UI") : new FontFamily("Microsoft YaHei UI, Segoe UI"),
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 17
                };
                Grid.SetColumn(val, 1);

                row.Children.Add(lbl);
                row.Children.Add(val);
                stack.Children.Add(row);
            }
        }

        card.Child = stack;
        return card;
    }

    private static UIElement BuildAppsList(IReadOnlyList<DialogAppPreview> apps)
    {
        var outer = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 2, 0, 0)
        };
        outer.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");
        outer.SetResourceReference(Border.BorderBrushProperty, "Line");

        var scroll = new ScrollViewer
        {
            MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var listStack = new StackPanel();

        for (int i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(0, 0, 0, i == apps.Count - 1 ? 0 : 4)
            };
            rowBorder.SetResourceReference(Border.BackgroundProperty, "Surface");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconBox = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            iconBox.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");

            var icon = ShellIcon.Get(app.Target);
            if (icon != null)
            {
                var img = new Image { Source = icon, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                iconBox.Child = img;
            }
            else
            {
                var g = new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets"), Text = "\uE756", FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                g.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                iconBox.Child = g;
            }
            Grid.SetColumn(iconBox, 0);
            grid.Children.Add(iconBox);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = app.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var pathBlock = new TextBlock { Text = app.Target, FontSize = 11.5, FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
            pathBlock.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            info.Children.Add(pathBlock);
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            rowBorder.Child = grid;
            listStack.Children.Add(rowBorder);
        }

        scroll.Content = listStack;
        outer.Child = scroll;
        return outer;
    }

    private static UIElement BuildCallout(string text, DialogTone tone)
    {
        (string bgKey, string fgKey, string lineKey) = tone switch
        {
            DialogTone.Danger => ("DangerSoft", "Danger", "DangerLine"),
            DialogTone.Warn => ("WarnSoft", "Warn", "WarnLine"),
            _ => ("AccentSoft", "Accent", "Line")
        };

        var box = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 9, 11, 9),
            Margin = new Thickness(0, 12, 0, 0)
        };
        box.SetResourceReference(Border.BackgroundProperty, bgKey);
        box.SetResourceReference(Border.BorderBrushProperty, lineKey);

        var dock = new DockPanel();
        var icon = new TextBlock
        {
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Text = tone == DialogTone.Accent ? "\uE946" : "\uE7BA",
            FontSize = 13,
            Margin = new Thickness(0, 2, 8, 0),
            VerticalAlignment = VerticalAlignment.Top
        };
        icon.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);

        var tb = new TextBlock
        {
            Text = text,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        dock.Children.Add(tb);

        box.Child = dock;
        return box;
    }

    private static (string bgKey, string fgKey) ToneKeys(DialogTone tone) => tone switch
    {
        DialogTone.Danger => ("DangerSoft", "Danger"),
        DialogTone.Warn => ("WarnSoft", "Warn"),
        _ => ("AccentSoft", "Accent")
    };

    private static Button CreateButton(string text, string bgKey, string fgKey, string borderKey, string hoverBgKey, string hoverBorderKey, bool bold)
    {
        var btn = new Button
        {
            Content = text,
            Padding = new Thickness(16, 8, 16, 8),
            FontSize = 13,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Cursor = System.Windows.Input.Cursors.Hand,
            BorderThickness = new Thickness(1)
        };
        btn.SetResourceReference(Control.BackgroundProperty, bgKey);
        btn.SetResourceReference(Control.ForegroundProperty, fgKey);
        btn.SetResourceReference(Control.BorderBrushProperty, borderKey);

        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border)) { Name = "Bg" };
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenterFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(presenterFactory);
        template.VisualTree = borderFactory;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension(hoverBgKey), "Bg"));
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension(hoverBorderKey), "Bg"));
        template.Triggers.Add(hover);

        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.84, "Bg"));
        template.Triggers.Add(pressed);

        var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "Bg"));
        template.Triggers.Add(focused);

        btn.Template = template;
        return btn;
    }
}
