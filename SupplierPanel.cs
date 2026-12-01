using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

internal sealed class SupplierPanel : IDisposable
{
    private const int ScrollGutter = 12;
    private const int ActionButtonSize = 24;
    private const int ActionButtonGap = 4;
    private const int ActionInset = 4;
    private const string NewApiLabel = "New API";
    private const string Sub2ApiLabel = "Sub2API";
    private const string CustomLabel = "自定义";
    private const string RepositoryUrl = "https://github.com/sueenthear/codexpp-relay-station-status";
    private static readonly ControlTemplate CompactScrollTemplate = (ControlTemplate)XamlReader.Parse(@"
<ControlTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                 xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""ScrollViewer"">
  <Grid>
    <Grid.ColumnDefinitions>
      <ColumnDefinition Width=""*""/>
      <ColumnDefinition Width=""Auto""/>
    </Grid.ColumnDefinitions>
    <ScrollContentPresenter x:Name=""PART_ScrollContentPresenter"" Content=""{TemplateBinding Content}""
                            CanContentScroll=""{TemplateBinding CanContentScroll}""/>
    <Border Grid.Column=""1"" Width=""" + ScrollGutter + @""">
      <ScrollBar x:Name=""PART_VerticalScrollBar"" Orientation=""Vertical"" Focusable=""False""
                 Width=""Auto"" MinWidth=""0"" HorizontalAlignment=""Stretch""
                 Maximum=""{TemplateBinding ScrollableHeight}"" ViewportSize=""{TemplateBinding ViewportHeight}""
                 Value=""{Binding VerticalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}""
                 Foreground=""{TemplateBinding Foreground}"" Visibility=""{TemplateBinding ComputedVerticalScrollBarVisibility}"">
        <ScrollBar.Resources>
          <ControlTemplate x:Key=""PageArea"" TargetType=""RepeatButton"">
            <Border Background=""Transparent""/>
          </ControlTemplate>
        </ScrollBar.Resources>
        <ScrollBar.Template>
          <ControlTemplate TargetType=""ScrollBar"">
            <Track x:Name=""PART_Track"" Orientation=""Vertical"" IsDirectionReversed=""True"">
              <Track.DecreaseRepeatButton>
                <RepeatButton Focusable=""False"" Command=""ScrollBar.PageUpCommand"" Template=""{StaticResource PageArea}""/>
              </Track.DecreaseRepeatButton>
              <Track.Thumb>
                <Thumb Foreground=""{TemplateBinding Foreground}"">
                  <Thumb.Template>
                    <ControlTemplate TargetType=""Thumb"">
                      <Grid Background=""Transparent"">
                        <Border x:Name=""Grip"" Width=""4"" HorizontalAlignment=""Center"" CornerRadius=""3""
                                Opacity=""0.66"" Background=""{TemplateBinding Foreground}""/>
                      </Grid>
                      <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                          <Setter TargetName=""Grip"" Property=""Width"" Value=""6""/>
                          <Setter TargetName=""Grip"" Property=""Opacity"" Value=""1""/>
                        </Trigger>
                        <Trigger Property=""IsDragging"" Value=""True"">
                          <Setter TargetName=""Grip"" Property=""Width"" Value=""6""/>
                          <Setter TargetName=""Grip"" Property=""Opacity"" Value=""1""/>
                        </Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
              <Track.IncreaseRepeatButton>
                <RepeatButton Focusable=""False"" Command=""ScrollBar.PageDownCommand"" Template=""{StaticResource PageArea}""/>
              </Track.IncreaseRepeatButton>
            </Track>
          </ControlTemplate>
        </ScrollBar.Template>
      </ScrollBar>
    </Border>
  </Grid>
</ControlTemplate>");
    private readonly Brush text, muted, accent, track, activeTrack, field, rule, scrollGrip;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private readonly TokenVault vault;
    private readonly Window window;
    private readonly Border surface;
    private readonly SolidColorBrush defaultBackground;
    private readonly UsagePane usagePane;
    private readonly PanelPreferences preferences;
    private readonly bool dark;
    private readonly Grid page = new Grid();
    private readonly StackPanel rows = new StackPanel();
    private readonly Dictionary<string, SupplierState> states = new Dictionary<string, SupplierState>(StringComparer.Ordinal);
    private readonly Dictionary<int, SupplierState> inFlight = new Dictionary<int, SupplierState>();
    private readonly Queue<SupplierState> waiting = new Queue<SupplierState>();
    private readonly Border thumb = new Border { CornerRadius = new CornerRadius(5), IsHitTestVisible = false };
    private readonly TranslateTransform thumbOffset = new TranslateTransform();
    private readonly Button[] tabs = new Button[4];
    private readonly FrameworkElement supplierPage;
    private readonly FrameworkElement settingsPage;
    private Border tokenControls;
    private TextBlock tokenTitle, feedback;
    private PasswordBox tokenInput;
    private TextBox userInput, customBalance, customRatio;
    private ComboBox configMode;
    private Grid newApiFields, customFields;
    private Button removeToken, restoreAutomatic;
    private SupplierState editing;
    private int request;
    private int activeTab;
    private string currentSupplier = "";
    private bool opened;

    public Grid View { get; private set; }
    public Grid DragArea { get; private set; }
    public bool CacheUiEnabled { get { return preferences.cacheUi != false; } }

    internal SupplierPanel(bool dark, string dataDir, Border surface, Window window = null, string version = "")
    {
        this.dark = dark;
        this.window = window;
        this.surface = surface;
        defaultBackground = surface.Background as SolidColorBrush;
        text = Paint(dark ? "#FFF5F6F8" : "#FF20252E");
        muted = Paint(dark ? "#FFC1C7D1" : "#FF515A68");
        accent = Paint(dark ? "#FF9AC6FF" : "#FF174FB0");
        track = Paint(dark ? "#3A9BACCC" : "#161D3556");
        activeTrack = Paint(dark ? "#FF414C62" : "#FFF9FCFF");
        field = Paint(dark ? "#52495162" : "#BAFFFFFF");
        rule = Paint(dark ? "#45A5B4CC" : "#38374B65");
        scrollGrip = Paint(dark ? "#FFA3B1C5" : "#FF65768D");
        vault = new TokenVault(dataDir);
        preferences = vault.LoadPanel();
        usagePane = new UsagePane(dataDir, ForwardUsage);
        System.Windows.Media.TextOptions.SetTextFormattingMode(surface, TextFormattingMode.Display);
        surface.UseLayoutRounding = true;

        View = new Grid();
        View.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        View.RowDefinitions.Add(new RowDefinition());
        DragArea = new Grid { Background = Brushes.Transparent };
        View.Children.Add(DragArea);
        DragArea.Children.Add(BuildTabs());
        var divider = new Border { Background = rule, Height = 1, VerticalAlignment = VerticalAlignment.Bottom };
        DragArea.Children.Add(divider);

        supplierPage = BuildSuppliers();
        settingsPage = BuildSettings(version);
        Grid.SetRow(page, 1);
        View.Children.Add(page);
        ApplyAppearance();
        ShowTab(preferences.tab);
    }

    private Grid BuildTabs()
    {
        var wrapper = new Grid
        {
            Width = 280, Height = 32, Margin = new Thickness(12, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
        };
        wrapper.Children.Add(new Border { CornerRadius = new CornerRadius(7), Background = track });
        var segments = new Grid { Margin = new Thickness(3) };
        wrapper.Children.Add(segments);
        thumb.Background = activeTrack;
        thumb.RenderTransform = thumbOffset;
        segments.Children.Add(thumb);
        var labels = new[] { "供应商", "统计", "请求", "设置" };
        for (int index = 0; index < labels.Length; index++)
        {
            segments.ColumnDefinitions.Add(new ColumnDefinition());
            int target = index;
            var tab = FlatButton(labels[index], Brushes.Transparent, text);
            tab.Click += (sender, args) => ShowTab(target);
            tab.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key != Key.Left && args.Key != Key.Right) return;
                var next = (target + (args.Key == Key.Left ? tabs.Length - 1 : 1)) % tabs.Length;
                ShowTab(next);
                tabs[next].Focus();
                args.Handled = true;
            };
            tabs[index] = tab;
            Grid.SetColumn(tab, index);
            segments.Children.Add(tab);
        }
        return wrapper;
    }

    private void ShowTab(int index)
    {
        if (index != activeTab && thumb.ActualWidth > 0 && SystemParameters.ClientAreaAnimation)
        {
            var offset = (activeTab - index) * thumb.ActualWidth + thumbOffset.X;
            thumbOffset.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(offset, 0, new Duration(TimeSpan.FromMilliseconds(155)))
                { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }
        Grid.SetColumn(thumb, index);
        activeTab = index;
        for (int item = 0; item < tabs.Length; item++)
        {
            tabs[item].Foreground = item == index ? accent : muted;
            tabs[item].FontWeight = item == index ? FontWeights.SemiBold : FontWeights.Normal;
            AutomationProperties.SetItemStatus(tabs[item], item == index ? "已选中" : "");
        }
        var target = index == 0 ? supplierPage : index == 3 ? settingsPage : usagePane.View;
        if ((index == 1 || index == 2) && window != null)
        {
            window.MinWidth = 760;
            if (window.Width < window.MinWidth) window.Width = window.MinWidth;
        }
        else if (window != null) window.MinWidth = 540;
        foreach (FrameworkElement child in page.Children)
            child.Visibility = child == target ? Visibility.Visible : Visibility.Collapsed;
        if (!page.Children.Contains(target)) page.Children.Add(target);
        if ((index == 1 || index == 2) && window != null) usagePane.Show(index, IsDarkBackground());
        preferences.tab = index;
        SavePanel();
    }

    private void ForwardUsage(string raw)
    {
        UsageMessage message;
        try { message = json.Deserialize<UsageMessage>(raw); }
        catch (Exception error) {
            if (error is ArgumentException || error is InvalidOperationException) return;
            throw;
        }
        if (message == null) return;
        if (message.command == "show_requests") ShowTab(2);
        else if (message.command == "load_gateway_balances")
        {
            var billing = states.Values.Where(state => !state.IsCustom && state.Result != null &&
                state.Result.balance != null && state.Result.balance.scope == "account").Select(state => new
                {
                    providerId = state.Entry.id,
                    provider = state.Entry.name,
                    baseUrl = "",
                    amount = state.Result.balance.amount,
                    currency = state.Result.balance.unit
                }).ToArray();
            Send(new { type = "usage", message.id, message.command, billing });
        }
        else Send(new { type = "usage", message.id, message.command, args = message.args });
    }

    private FrameworkElement BuildSettings(string version)
    {
        var content = new StackPanel { Margin = new Thickness(16, 10, 16, 14) };
        content.Children.Add(Caption("外观", text, 13));
        var appearanceHint = Caption("调整悬浮窗的背景与透明程度。", muted, 11);
        appearanceHint.Margin = new Thickness(0, 2, 0, 6);
        content.Children.Add(appearanceHint);

        var appearance = new StackPanel { Margin = new Thickness(12, 9, 12, 9) };
        var opacityHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var opacityName = Caption("背景不透明度", text, 12);
        opacityName.FontWeight = FontWeights.SemiBold;
        opacityHeader.Children.Add(opacityName);
        var percent = Caption(preferences.opacity.ToString() + "%", accent, 12);
        percent.FontWeight = FontWeights.SemiBold;
        percent.Width = 44;
        percent.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(percent, Dock.Right);
        opacityHeader.Children.Add(percent);
        appearance.Children.Add(opacityHeader);
        var slider = new Slider
        {
            Minimum = 35, Maximum = 100, Value = preferences.opacity,
            TickFrequency = 1, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(slider, "背景不透明度");
        slider.ValueChanged += (sender, input) =>
        {
            preferences.opacity = (int)input.NewValue;
            percent.Text = preferences.opacity.ToString() + "%";
            ApplyAppearance();
            SavePanel();
        };
        appearance.Children.Add(slider);

        var cacheRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        var cacheDescription = new StackPanel();
        var cacheName = Caption("界面缓存", text, 12);
        cacheName.FontWeight = FontWeights.SemiBold;
        cacheDescription.Children.Add(cacheName);
        var cacheHint = Caption("保留已加载界面，加快再次打开。", muted, 11);
        cacheHint.Margin = new Thickness(0, 2, 0, 0);
        cacheDescription.Children.Add(cacheHint);
        cacheRow.Children.Add(cacheDescription);
        var cacheToggle = new CheckBox
        {
            IsChecked = preferences.cacheUi != false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 2, 0)
        };
        AutomationProperties.SetName(cacheToggle, "界面缓存");
        cacheToggle.Checked += (sender, input) => { preferences.cacheUi = true; SavePanel(); };
        cacheToggle.Unchecked += (sender, input) => { preferences.cacheUi = false; SavePanel(); };
        DockPanel.SetDock(cacheToggle, Dock.Right);
        cacheRow.Children.Add(cacheToggle);
        appearance.Children.Add(cacheRow);

        var colorRow = new Grid { Margin = new Thickness(0, 7, 0, 0) };
        colorRow.ColumnDefinitions.Add(new ColumnDefinition());
        colorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
        var colorName = Caption("背景色", text, 12);
        colorName.VerticalAlignment = VerticalAlignment.Center;
        colorRow.Children.Add(colorName);
        var color = new TextBox
        {
            Text = preferences.background, MaxLength = 7, Height = 28,
            Margin = new Thickness(8, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center
        };
        StyleInput(color, "背景色 RGB 字符串");
        color.ToolTip = "#FFFFFF";
        color.LostFocus += (sender, input) => CommitColor(color);
        color.KeyDown += (sender, input) => { if (input.Key == Key.Enter) CommitColor(color); };
        Grid.SetColumn(color, 1);
        colorRow.Children.Add(color);
        appearance.Children.Add(colorRow);
        content.Children.Add(Card(appearance));

        var projectTitle = Caption("项目", text, 13);
        projectTitle.Margin = new Thickness(0, 12, 0, 0);
        content.Children.Add(projectTitle);
        var projectHint = Caption("开源地址与当前安装版本。", muted, 11);
        projectHint.Margin = new Thickness(0, 2, 0, 6);
        content.Children.Add(projectHint);

        var project = new StackPanel { Margin = new Thickness(12, 9, 12, 9) };
        var repositoryName = Caption("仓库地址", text, 12);
        repositoryName.FontWeight = FontWeights.SemiBold;
        repositoryName.Margin = new Thickness(0, 0, 0, 6);
        project.Children.Add(repositoryName);
        var repository = new TextBlock
        {
            Text = RepositoryUrl, Foreground = accent, FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };
        repository.ToolTip = RepositoryUrl;
        AutomationProperties.SetName(repository, "仓库地址");
        var link = FlatButton("打开", track, accent);
        link.Height = 28;
        link.Width = 54;
        link.Margin = new Thickness(8, 0, 0, 0);
        link.ToolTip = "打开仓库网页";
        AutomationProperties.SetName(link, "打开仓库网页");
        var address = new DockPanel();
        DockPanel.SetDock(link, Dock.Right);
        address.Children.Add(link);
        address.Children.Add(repository);
        link.Click += (sender, input) =>
        {
            var uri = WebAddress(RepositoryUrl);
            if (uri == null) return;
            try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { }
        };
        project.Children.Add(address);
        var versionRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        versionRow.ColumnDefinitions.Add(new ColumnDefinition());
        versionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var versionName = Caption("版本信息", muted, 11);
        versionName.VerticalAlignment = VerticalAlignment.Center;
        versionRow.Children.Add(versionName);
        var versionValue = Caption(version, text, 12);
        versionValue.FontWeight = FontWeights.SemiBold;
        versionValue.MinWidth = 44;
        versionValue.TextAlignment = TextAlignment.Right;
        Grid.SetColumn(versionValue, 1);
        versionRow.Children.Add(versionValue);
        if (string.IsNullOrWhiteSpace(version)) versionRow.ToolTip = "版本信息未提供";
        project.Children.Add(versionRow);
        content.Children.Add(Card(project));
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content,
            Template = CompactScrollTemplate, Foreground = scrollGrip };
    }

    private Border Card(FrameworkElement content)
    {
        return new Border
        {
            Background = activeTrack, BorderBrush = rule, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7), Padding = new Thickness(1), Child = content, Margin = new Thickness(0, 0, 7, 0)
        };
    }

    private static Uri WebAddress(string value)
    {
        Uri uri;
        return Uri.TryCreate((value ?? "").Trim(), UriKind.Absolute, out uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) && uri.UserInfo.Length == 0 ? uri : null;
    }

    private void CommitColor(TextBox color)
    {
        var value = color.Text.Trim();
        if (value.Length > 0 && !Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$"))
        {
            color.Text = preferences.background;
            return;
        }
        preferences.background = value.ToUpperInvariant();
        color.Text = preferences.background;
        ApplyAppearance();
        SavePanel();
    }

    private void ApplyAppearance()
    {
        Color color = defaultBackground == null ? (dark ? Color.FromRgb(36, 37, 43) : Color.FromRgb(248, 249, 252)) : defaultBackground.Color;
        if (Regex.IsMatch(preferences.background ?? "", "^#[0-9a-fA-F]{6}$"))
            color = (Color)ColorConverter.ConvertFromString(preferences.background);
        surface.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(preferences.opacity * 255 / 100.0), color.R, color.G, color.B));
        bool useDark = IsDarkBackground();
        Recolor(text, useDark ? "#FFF5F6F8" : "#FF20252E");
        Recolor(muted, useDark ? "#FFC1C7D1" : "#FF515A68");
        Recolor(accent, useDark ? "#FF9AC6FF" : "#FF174FB0");
        Recolor(track, useDark ? "#3A9BACCC" : "#161D3556");
        Recolor(activeTrack, useDark ? "#FF414C62" : "#FFF9FCFF");
        Recolor(field, useDark ? "#52495162" : "#BAFFFFFF");
        Recolor(rule, useDark ? "#45A5B4CC" : "#38374B65");
        Recolor(scrollGrip, useDark ? "#FFA3B1C5" : "#FF65768D");
        if (window != null)
        {
            var close = window.FindName("CloseButton") as Button;
            if (close != null) close.Foreground = text;
            var pin = window.FindName("PinButton") as System.Windows.Controls.Primitives.ToggleButton;
            if (pin != null)
            {
                pin.Foreground = text;
                pin.BorderBrush = accent;
                pin.Background = track;
            }
            if (activeTab == 1 || activeTab == 2) usagePane.Show(activeTab, useDark);
        }
    }

    private static void Recolor(Brush brush, string value)
    {
        var solid = (SolidColorBrush)brush;
        if (!solid.IsFrozen) solid.Color = (Color)ColorConverter.ConvertFromString(value);
    }

    private bool IsDarkBackground()
    {
        var color = ((SolidColorBrush)surface.Background).Color;
        return (color.R * 299 + color.G * 587 + color.B * 114) < 128000;
    }

    public void RestoreSize()
    {
        if (window == null) return;
        if (preferences.width >= 540 && preferences.width <= 5000) window.Width = Math.Max(window.MinWidth, preferences.width);
        if (preferences.height >= 300 && preferences.height <= 4000) window.Height = preferences.height;
    }

    private void SavePanel()
    {
        try { vault.SavePanel(preferences); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        if (window != null)
        {
            preferences.width = window.ActualWidth;
            preferences.height = window.ActualHeight;
        }
        SavePanel();
        usagePane.Dispose();
    }

    private Grid BuildSuppliers()
    {
        var body = new Grid { Margin = new Thickness(12, 8, 12, 10) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        body.RowDefinitions.Add(new RowDefinition());

        tokenControls = BuildTokenControls();
        body.Children.Add(tokenControls);

        var labels = TableColumns();
        var supplierLabel = Caption("供应商", muted, 11);
        supplierLabel.Padding = new Thickness(19, 0, 0, 0);
        AddCell(labels, 0, supplierLabel);
        AddCell(labels, 1, Caption("余额", muted, 11));
        AddCell(labels, 2, Caption("倍率", muted, 11));
        var actionLabel = Caption("操作", muted, 11);
        actionLabel.TextAlignment = TextAlignment.Right;
        AddCell(labels, 3, actionLabel);
        var heading = new Border
        {
            Background = track, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, ScrollGutter, 2), Child = labels
        };
        Grid.SetRow(heading, 1);
        body.Children.Add(heading);
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Foreground = scrollGrip,
            Template = CompactScrollTemplate,
            Content = rows
        };
        Grid.SetRow(scroll, 2);
        body.Children.Add(scroll);
        rows.Children.Add(Caption("正在同步…", muted));
        return body;
    }

    private Grid TableColumns()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 120 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 92 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 56 });
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(2 * ActionButtonSize + ActionButtonGap + 2 * ActionInset)
        });
        return grid;
    }

    private static void AddCell(Grid grid, int column, FrameworkElement cell)
    {
        cell.Margin = column == 3 ? new Thickness(ActionInset, 0, ActionInset, 0) : new Thickness(6, 0, 4, 0);
        cell.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(cell, column);
        grid.Children.Add(cell);
    }

    public void Receive(string line, Action<Message> handleWindowMessage = null)
    {
        Message message;
        try { message = json.Deserialize<Message>(line); }
        catch (ArgumentException) { return; }
        catch (InvalidOperationException) { return; }
        if (message == null) return;
        if (message.type == "trigger" || message.type == "anchorHover")
        {
            if (handleWindowMessage != null) handleWindowMessage(message);
            return;
        }
        if (message.type == "inventory") SetInventory(message.suppliers ?? new Supplier[0]);
        if (message.type == "billing" && message.result != null) ShowBilling(message.request, message.result);
        if (message.type == "usageResult" && message.resultJson != null) usagePane.Reply(message.resultJson);
        if (message.type == "current")
        {
            currentSupplier = message.supplierId;
            foreach (var state in states.Values) UpdateCurrent(state);
        }
    }

    private void SetInventory(Supplier[] entries)
    {
        var previous = new Dictionary<string, SupplierState>(states, StringComparer.Ordinal);
        states.Clear();
        rows.Children.Clear();
        foreach (var entry in entries)
        {
            SupplierState state;
            if (!previous.TryGetValue(entry.id, out state) || state.Entry.site != entry.site)
                state = new SupplierState { Preference = vault.LoadPreference(entry.id) };
            state.Entry = entry;
            if (state.Result == null && state.RefreshedAt == 0)
            {
                var cached = vault.LoadBilling(entry.site, state.Preference == null ? null : state.Preference.mode);
                if (cached != null) { state.Result = cached.result; state.RefreshedAt = cached.at; }
            }
            states[entry.id] = state;
            rows.Children.Add(BuildSupplierRow(state));
            RenderBilling(state);
            if (!opened && (state.RefreshedAt <= 0 || DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - state.RefreshedAt > 30 * 60 * 1000))
                QueueRefresh(state);
        }
        opened = true;
        if (editing != null && !IsCurrent(editing)) CloseTokenControls();
        if (rows.Children.Count == 0) rows.Children.Add(Caption("暂无供应商", muted));
        PumpQueries();
    }

    private Border BuildSupplierRow(SupplierState state)
    {
        var cells = TableColumns();
        cells.Height = 34;
        var supplier = new Grid();
        supplier.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(19) });
        supplier.ColumnDefinitions.Add(new ColumnDefinition());
        state.CurrentDot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = Paint("#FF37B477"),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        supplier.Children.Add(state.CurrentDot);
        var name = Caption(state.Entry.name, text, trim: true);
        name.FontWeight = FontWeights.SemiBold;
        name.ToolTip = state.Entry.name;
        Grid.SetColumn(name, 1);
        supplier.Children.Add(name);
        AddCell(cells, 0, supplier);
        UpdateCurrent(state);
        state.Balance = Caption("", text, trim: true);
        state.Ratio = Caption("", text, trim: true);
        AddCell(cells, 1, state.Balance);
        AddCell(cells, 2, state.Ratio);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var refresh = RefreshButton();
        refresh.Click += (sender, args) => { QueueRefresh(state); PumpQueries(); };
        var gear = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 10 3 H 14 L 15 6 L 18 7 L 21 6 L 23 10 L 21 12 L 21 14 L 23 16 L 21 20 L 18 19 L 15 20 L 14 23 H 10 L 9 20 L 6 19 L 3 20 L 1 16 L 3 14 V 12 L 1 10 L 3 6 L 6 7 L 9 6 Z M 15.5 13 A 3.5 3.5 0 1 1 8.5 13 A 3.5 3.5 0 1 1 15.5 13"),
            Stroke = accent, StrokeThickness = 1.6, Width = 13, Height = 13, Stretch = Stretch.Uniform
        };
        var config = FlatButton(gear, track, accent);
        config.Height = config.Width = ActionButtonSize;
        config.Padding = new Thickness(0);
        config.Margin = new Thickness(ActionButtonGap, 0, 0, 0);
        config.ToolTip = "配置供应商";
        AutomationProperties.SetName(config, "配置供应商");
        config.Click += (sender, args) => OpenTokenControls(state);
        actions.Children.Add(refresh);
        actions.Children.Add(config);
        AddCell(cells, 3, actions);
        state.Refresh = refresh;
        return new Border { BorderBrush = rule, BorderThickness = new Thickness(0, 1, 0, 0), Child = cells };
    }

    private void UpdateCurrent(SupplierState state)
    {
        state.CurrentDot.Visibility = state.Entry.id == currentSupplier ? Visibility.Visible : Visibility.Hidden;
        state.CurrentDot.ToolTip = state.Entry.id == currentSupplier ? "当前供应商" : null;
    }

    private Button RefreshButton()
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 13.5 5.5 A 5.5 5.5 0 1 0 14 10 M 14 2.5 V 6.5 H 10"),
            Stroke = accent, StrokeThickness = 1.4, Width = 12, Height = 12, Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center
        };
        var button = FlatButton(icon, track, accent);
        button.Width = button.Height = ActionButtonSize;
        button.Padding = new Thickness(0);
        button.ToolTip = "刷新此供应商";
        AutomationProperties.SetName(button, "刷新此供应商");
        return button;
    }

    private bool IsCurrent(SupplierState state)
    {
        SupplierState current;
        return states.TryGetValue(state.Entry.id, out current) && current == state;
    }

    private void QueueRefresh(SupplierState state, bool credentialsChanged = false)
    {
        if (!state.Entry.queryable || state.IsCustom) return;
        if (state.Pending)
        {
            if (credentialsChanged) state.RefreshAgain = true;
            return;
        }
        if (state.Queued) return;
        state.Queued = true;
        waiting.Enqueue(state);
        RenderBilling(state);
    }

    private void PumpQueries()
    {
        while (inFlight.Count < 3 && waiting.Count > 0)
        {
            var state = waiting.Dequeue();
            state.Queued = false;
            if (!IsCurrent(state) || state.IsCustom) continue;
            state.Pending = true;
            inFlight[++request] = state;
            var mode = state.Preference == null ? null : state.Preference.mode;
            Send(new { type = "query", request, id = state.Entry.id, site = state.Entry.site,
                mode, access = mode == "sub2api" ? null : vault.Load(state.Entry.site) });
        }
    }

    private void ShowBilling(int requestId, Billing result)
    {
        SupplierState state;
        if (!inFlight.TryGetValue(requestId, out state)) return;
        inFlight.Remove(requestId);
        state.Pending = false;
        if (IsCurrent(state))
        {
            if (state.RefreshAgain)
            {
                state.RefreshAgain = false;
                QueueRefresh(state);
            }
            else
            {
                state.Result = result;
                state.RefreshedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                try { vault.SaveBilling(state.Entry.site, state.Preference == null ? null : state.Preference.mode, state.RefreshedAt, result); }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
                RenderBilling(state);
            }
        }
        PumpQueries();
    }

    private void RenderBilling(SupplierState state)
    {
        var result = state.Result;
        var balance = result == null ? null : result.balance;
        var ratio = result == null ? null : result.ratio;
        state.Balance.Text = state.IsCustom ? state.Preference.balance ?? "" : balance == null ? "" :
            balance.amount.ToString("0.##", CultureInfo.CurrentCulture) + " " + balance.unit;
        state.Balance.ToolTip = state.IsCustom ? state.Balance.Text : balance == null ? null : balance.scope == "key" ? "API Key 额度" :
            balance.scope == "subscription" ? "订阅剩余额度" : "账户余额";
        state.Ratio.Text = state.IsCustom ? state.Preference.ratio ?? "" : ratio.HasValue ? ratio.Value.ToString("0.####", CultureInfo.CurrentCulture) + "×" : "";
        state.Ratio.ToolTip = state.IsCustom ? state.Ratio.Text : !ratio.HasValue ? null : result.ratioSource == "latest" ? "最近消费记录" :
            result.ratioSource == "published" ? "站点公布的分组倍率" : "生效倍率";
        state.Refresh.Visibility = state.Entry.queryable && !state.IsCustom ? Visibility.Visible : Visibility.Hidden;
        state.Refresh.IsEnabled = !state.Pending && !state.Queued;
    }

    private sealed class SupplierState
    {
        internal Supplier Entry;
        internal Billing Result;
        internal long RefreshedAt;
        internal System.Windows.Shapes.Ellipse CurrentDot;
        internal SupplierPreference Preference;
        internal bool IsCustom { get { return Preference != null && Preference.mode == "custom"; } }
        internal bool Queued, Pending, RefreshAgain;
        internal TextBlock Ratio, Balance;
        internal Button Refresh;
    }

    private Border BuildTokenControls()
    {
        var section = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var close = FlatButton("×", Brushes.Transparent, muted);
        close.Width = close.Height = 24;
        close.Padding = new Thickness(0);
        close.ToolTip = "关闭供应商配置";
        AutomationProperties.SetName(close, "关闭供应商配置");
        close.Click += (sender, args) => CloseTokenControls();
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        tokenTitle = Caption("", text, trim: true);
        tokenTitle.FontWeight = FontWeights.SemiBold;
        tokenTitle.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(tokenTitle);
        section.Children.Add(header);
        var modeRow = new DockPanel { Margin = new Thickness(0, 0, 0, 7), LastChildFill = false };
        var modeLabel = Caption("配置方式", muted);
        modeLabel.VerticalAlignment = VerticalAlignment.Center;
        modeLabel.Margin = new Thickness(0, 0, 8, 0);
        modeRow.Children.Add(modeLabel);
        configMode = new ComboBox { Width = 118, Height = 26, VerticalContentAlignment = VerticalAlignment.Center };
        configMode.Items.Add(NewApiLabel);
        configMode.Items.Add(Sub2ApiLabel);
        configMode.Items.Add(CustomLabel);
        AutomationProperties.SetName(configMode, "配置方式");
        configMode.SelectionChanged += (sender, args) => ShowConfigurationMode();
        modeRow.Children.Add(configMode);
        restoreAutomatic = FlatButton("恢复自动", Brushes.Transparent, muted);
        restoreAutomatic.Click += (sender, args) => RestoreAutomatic();
        DockPanel.SetDock(restoreAutomatic, Dock.Right);
        modeRow.Children.Add(restoreAutomatic);
        section.Children.Add(modeRow);

        var fields = new Grid();
        fields.ColumnDefinitions.Add(new ColumnDefinition());
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(85) });
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var title = Caption("New API 访问令牌", muted, 12);
        var userLabel = Caption("User ID", muted, 11);
        title.Margin = userLabel.Margin = new Thickness(0, 0, 0, 4);
        Grid.SetColumn(userLabel, 1);
        fields.Children.Add(title);
        fields.Children.Add(userLabel);
        tokenInput = new PasswordBox { MaxLength = 2048, VerticalContentAlignment = VerticalAlignment.Center };
        userInput = new TextBox { MaxLength = 24, VerticalContentAlignment = VerticalAlignment.Center };
        removeToken = FlatButton("清除", Brushes.Transparent, muted);
        removeToken.Click += (sender, args) => ClearToken();
        tokenInput.KeyDown += (sender, args) => { if (args.Key == Key.Enter) SaveConfiguration(); };
        StyleInput(tokenInput, "New API 访问令牌");
        StyleInput(userInput, "User ID（按站点要求填写）");
        userInput.ToolTip = "User ID（按站点要求填写）";
        Grid.SetColumn(userInput, 1);
        Grid.SetColumn(removeToken, 2);
        foreach (var control in new Control[] { tokenInput, userInput, removeToken })
        {
            control.Margin = new Thickness(0, 0, 5, 0);
            control.Height = 27;
            Grid.SetRow(control, 1);
            fields.Children.Add(control);
        }
        newApiFields = fields;
        section.Children.Add(newApiFields);

        customFields = new Grid();
        customFields.ColumnDefinitions.Add(new ColumnDefinition());
        customFields.ColumnDefinitions.Add(new ColumnDefinition());
        customFields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        customFields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        customBalance = AddCustomInput("余额显示文字", 0);
        customRatio = AddCustomInput("倍率显示文字", 1);
        section.Children.Add(customFields);

        var footer = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
        var save = FlatButton("保存", track, accent);
        save.Height = 25;
        save.Click += (sender, args) => SaveConfiguration();
        DockPanel.SetDock(save, Dock.Right);
        footer.Children.Add(save);
        feedback = Caption("", muted, 11);
        feedback.VerticalAlignment = VerticalAlignment.Center;
        feedback.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(feedback);
        section.Children.Add(footer);
        return new Border
        {
            BorderBrush = rule, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8), Margin = new Thickness(0, 6, 0, 6), Child = section, Visibility = Visibility.Collapsed
        };
    }

    private TextBox AddCustomInput(string name, int column)
    {
        var label = Caption(name, muted);
        label.Margin = new Thickness(0, 0, 5, 4);
        Grid.SetColumn(label, column);
        customFields.Children.Add(label);
        var input = new TextBox { MaxLength = 80, Height = 27, Margin = new Thickness(0, 0, 5, 0),
            VerticalContentAlignment = VerticalAlignment.Center };
        StyleInput(input, name);
        Grid.SetColumn(input, column);
        Grid.SetRow(input, 1);
        input.KeyDown += (sender, args) => { if (args.Key == Key.Enter) SaveConfiguration(); };
        customFields.Children.Add(input);
        return input;
    }

    private void StyleInput(Control control, string name)
    {
        control.Background = field;
        control.Foreground = text;
        control.BorderBrush = rule;
        control.Padding = new Thickness(6, 0, 6, 0);
        AutomationProperties.SetName(control, name);
    }

    private void OpenTokenControls(SupplierState state)
    {
        editing = state;
        var access = vault.Load(state.Entry.site);
        tokenTitle.Text = state.Entry.name;
        tokenInput.Clear();
        userInput.Text = access == null ? "" : access.userId;
        removeToken.IsEnabled = access != null;
        customBalance.Text = state.IsCustom ? state.Preference.balance ?? "" : "";
        customRatio.Text = state.IsCustom ? state.Preference.ratio ?? "" : "";
        restoreAutomatic.Visibility = state.Preference == null ? Visibility.Collapsed : Visibility.Visible;
        var kind = state.Result == null ? state.Entry.kind : state.Result.kind;
        var mode = state.Preference == null ? null : state.Preference.mode;
        if (mode == "custom") configMode.SelectedItem = CustomLabel;
        else if (mode == "sub2api" || (mode == null && kind == "sub2api")) configMode.SelectedItem = Sub2ApiLabel;
        else if (mode == "newapi" || state.Entry.tokenAllowed) configMode.SelectedItem = NewApiLabel;
        else configMode.SelectedItem = CustomLabel;
        ShowConfigurationMode();
        tokenControls.Visibility = Visibility.Visible;
        configMode.Focus();
    }

    private void ShowConfigurationMode()
    {
        if (editing == null) return;
        var mode = configMode.SelectedItem as string;
        bool newApi = mode == NewApiLabel;
        newApiFields.Visibility = newApi ? Visibility.Visible : Visibility.Collapsed;
        customFields.Visibility = mode == CustomLabel ? Visibility.Visible : Visibility.Collapsed;
        bool canUseToken = editing.Entry.tokenAllowed;
        newApiFields.IsEnabled = canUseToken;
        feedback.Text = !newApi ? "" : !canUseToken ? "New API 令牌查询需要 HTTPS 站点地址。" :
            removeToken.IsEnabled ? "已保存本机令牌" : editing.Entry.hasGatewayToken ? "使用网关令牌" : "";
    }

    private void CloseTokenControls()
    {
        editing = null;
        tokenInput.Clear();
        tokenControls.Visibility = Visibility.Collapsed;
    }

    private void SaveConfiguration()
    {
        if (editing == null) return;
        var mode = configMode.SelectedItem as string;
        if (mode == Sub2ApiLabel)
        {
            SavePreference(new SupplierPreference { mode = "sub2api" });
            return;
        }
        if (mode == CustomLabel)
        {
            SavePreference(new SupplierPreference { mode = "custom", balance = customBalance.Text, ratio = customRatio.Text });
            return;
        }
        if (!editing.Entry.tokenAllowed) return;
        var token = tokenInput.Password.Trim();
        var userId = userInput.Text.Trim();
        var access = vault.Load(editing.Entry.site);
        if ((token.Length == 0 && access == null && !editing.Entry.hasGatewayToken) || token.Any(char.IsWhiteSpace) ||
            (userId.Length > 0 && !Regex.IsMatch(userId, "^[0-9]+$")))
        {
            feedback.Text = "请输入有效令牌。User ID 只能填写数字。";
            return;
        }
        try
        {
            if (token.Length > 0 || access != null && access.userId != userId)
                vault.Save(editing.Entry.site, new Access { token = token.Length > 0 ? token : access.token, userId = userId });
            SavePreference(new SupplierPreference { mode = "newapi" });
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException || error is CryptographicException)) throw;
            feedback.Text = "无法将令牌加密保存到本机。";
        }
    }

    private void RestoreAutomatic()
    {
        SavePreference(null);
    }

    private void SavePreference(SupplierPreference preference)
    {
        if (editing == null) return;
        try
        {
            var state = editing;
            vault.SavePreference(state.Entry.id, preference);
            state.Preference = preference;
            if (!state.IsCustom) state.Result = null;
            CloseTokenControls();
            RenderBilling(state);
            QueueRefresh(state, true);
            PumpQueries();
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException)) throw;
            feedback.Text = "无法保存供应商配置。";
        }
    }

    private void ClearToken()
    {
        if (editing == null) return;
        try
        {
            var state = editing;
            vault.Clear(state.Entry.site);
            tokenInput.Clear();
            userInput.Clear();
            removeToken.IsEnabled = false;
            ShowConfigurationMode();
            QueueRefresh(state, true);
            PumpQueries();
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException)) throw;
            feedback.Text = "无法清除本机令牌。";
        }
    }

    private void Send(object message)
    {
        try
        {
            Console.Out.WriteLine(json.Serialize(message));
            Console.Out.Flush();
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    private Button FlatButton(object content, Brush background, Brush foreground)
    {
        return new Button
        {
            Content = content, Background = background, Foreground = foreground, FontSize = 12,
            Padding = new Thickness(8, 0, 8, 0), Cursor = Cursors.Hand, Template = ButtonTemplate()
        };
    }

    private ControlTemplate ButtonTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Frame";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, track.Clone(), "Frame"));
        template.Triggers.Add(hover);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "Frame"));
        template.Triggers.Add(disabled);
        return template;
    }

    private static Brush Paint(string value) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)); }

    private static TextBlock Caption(string value, Brush brush, double size = 12, bool trim = false)
    {
        return new TextBlock
        {
            Text = value, Foreground = brush, FontSize = size,
            TextTrimming = trim ? TextTrimming.CharacterEllipsis : TextTrimming.None
        };
    }

    public sealed class Message
    {
        public string type { get; set; }
        public bool hovered { get; set; }
        public bool togglePin { get; set; }
        public bool background { get; set; }
        public AnchorBounds anchor { get; set; }
        public Supplier[] suppliers { get; set; }
        public int request { get; set; }
        public Billing result { get; set; }
        public string supplierId { get; set; }
        public string resultJson { get; set; }
    }

    public sealed class AnchorBounds
    {
        public double left { get; set; }
        public double top { get; set; }
    }

    public sealed class UsageMessage
    {
        public int id { get; set; }
        public string command { get; set; }
        public object args { get; set; }
    }

    public sealed class PanelPreferences
    {
        public int tab { get; set; }
        public int opacity { get; set; }
        public bool? cacheUi { get; set; }
        public string background { get; set; }
        public string repository { get; set; }
        public double width { get; set; }
        public double height { get; set; }
    }

    public sealed class BillingSnapshot
    {
        public long at { get; set; }
        public string mode { get; set; }
        public Billing result { get; set; }
    }

    public sealed class Supplier
    {
        public string id { get; set; }
        public string name { get; set; }
        public string kind { get; set; }
        public string site { get; set; }
        public bool queryable { get; set; }
        public bool tokenAllowed { get; set; }
        public bool hasGatewayToken { get; set; }
    }

    public sealed class Billing
    {
        public string kind { get; set; }
        public string state { get; set; }
        public Balance balance { get; set; }
        public double? ratio { get; set; }
        public string ratioSource { get; set; }
    }

    public sealed class Balance
    {
        public double amount { get; set; }
        public string unit { get; set; }
        public string scope { get; set; }
    }

    public sealed class Access
    {
        public string token { get; set; }
        public string userId { get; set; }
    }

    public sealed class SupplierPreference
    {
        public string mode { get; set; }
        public string balance { get; set; }
        public string ratio { get; set; }
    }

    internal sealed class TokenVault
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("relay-station-status:new-api");
        private readonly string folder;
        private readonly string preferences;
        private readonly string dataDir;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();

        public TokenVault(string path)
        {
            dataDir = path;
            folder = string.IsNullOrEmpty(path) ? "" : System.IO.Path.Combine(path, "credentials");
            preferences = string.IsNullOrEmpty(path) ? "" : System.IO.Path.Combine(path, "supplier-settings");
        }

        private T ReadJson<T>(string filename) where T : class
        {
            if (string.IsNullOrEmpty(dataDir)) return null;
            try { return json.Deserialize<T>(File.ReadAllText(System.IO.Path.Combine(dataDir, filename), Encoding.UTF8)); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private void WriteJson(string filename, object value)
        {
            if (!string.IsNullOrEmpty(dataDir))
                WriteAtomic(System.IO.Path.Combine(dataDir, filename), Encoding.UTF8.GetBytes(json.Serialize(value)));
        }

        public PanelPreferences LoadPanel()
        {
            var value = ReadJson<PanelPreferences>("panel.json") ?? new PanelPreferences();
            value.opacity = value.opacity >= 35 && value.opacity <= 100 ? value.opacity : 86;
            value.tab = value.tab >= 0 && value.tab <= 3 ? value.tab : 0;
            value.repository = RepositoryUrl;
            return value;
        }

        public void SavePanel(PanelPreferences panel)
        {
            WriteJson("panel.json", panel);
        }

        private static string BillingLocation(string site)
        {
            return Regex.IsMatch(site ?? "", "^[a-f0-9]{64}$") ? System.IO.Path.Combine("billing-cache", site + ".json") : null;
        }

        public BillingSnapshot LoadBilling(string site, string mode)
        {
            var filename = BillingLocation(site);
            if (filename == null) return null;
            var value = ReadJson<BillingSnapshot>(filename);
            return value != null && value.mode == mode ? value : null;
        }

        public void SaveBilling(string site, string mode, long at, Billing value)
        {
            var filename = BillingLocation(site);
            if (filename != null) WriteJson(filename, new BillingSnapshot { at = at, mode = mode, result = value });
        }

        private string Location(string site)
        {
            if (folder.Length == 0 || !Regex.IsMatch(site ?? "", "^[a-f0-9]{64}$")) return null;
            return System.IO.Path.Combine(folder, site + ".dpapi");
        }

        public Access Load(string site)
        {
            var location = Location(site);
            if (location == null || !File.Exists(location)) return null;
            try
            {
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(location), Entropy, DataProtectionScope.CurrentUser);
                try { return json.Deserialize<Access>(Encoding.UTF8.GetString(plain)); }
                finally { Array.Clear(plain, 0, plain.Length); }
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException ||
                    error is CryptographicException || error is ArgumentException || error is InvalidOperationException)) throw;
                return null;
            }
        }

        public void Save(string site, Access access)
        {
            var location = Location(site);
            if (location == null) throw new IOException("Missing local credential path.");
            var plain = Encoding.UTF8.GetBytes(json.Serialize(access));
            try
            {
                WriteAtomic(location, ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser));
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        private string PreferenceLocation(string id)
        {
            if (preferences.Length == 0 || string.IsNullOrEmpty(id)) return null;
            using (var hash = SHA256.Create())
            {
                var file = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-", "");
                return System.IO.Path.Combine(preferences, file + ".json");
            }
        }

        public SupplierPreference LoadPreference(string id)
        {
            var location = PreferenceLocation(id);
            if (location == null || !File.Exists(location)) return null;
            try
            {
                var value = json.Deserialize<SupplierPreference>(File.ReadAllText(location, Encoding.UTF8));
                return value != null && (value.mode == "custom" || value.mode == "newapi" || value.mode == "sub2api") ? value : null;
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException ||
                    error is ArgumentException || error is InvalidOperationException)) throw;
                return null;
            }
        }

        public void SavePreference(string id, SupplierPreference value)
        {
            var location = PreferenceLocation(id);
            if (location == null) throw new IOException("Missing supplier preference path.");
            if (value == null)
            {
                if (File.Exists(location)) File.Delete(location);
                return;
            }
            WriteAtomic(location, Encoding.UTF8.GetBytes(json.Serialize(value)));
        }

        private static void WriteAtomic(string location, byte[] data)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(location));
            var temporary = location + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, data);
                if (File.Exists(location)) File.Replace(temporary, location, null);
                else File.Move(temporary, location);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        public void Clear(string site)
        {
            var location = Location(site);
            if (location != null) File.Delete(location);
        }
    }
}
