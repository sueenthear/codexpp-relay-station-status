using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Interop;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

internal static class DetailsWindow
{
    private const string Layout = @"
<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Width=""820"" Height=""550"" MinWidth=""540"" MinHeight=""300""
        WindowStyle=""None"" ResizeMode=""CanResize""
        AllowsTransparency=""True"" Background=""Transparent"" Topmost=""True"" ShowInTaskbar=""False"">
  <Border x:Name=""Surface"" BorderThickness=""1"" CornerRadius=""8"">
    <Grid x:Name=""Shell"">
      <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" VerticalAlignment=""Top"" Margin=""0,8,8,0"">
        <Button x:Name=""CloseButton"" Width=""27"" Height=""27"" Background=""Transparent"" BorderThickness=""0"" Cursor=""Hand"">
          <Viewbox Width=""14"" Height=""14"">
            <Path Data=""M 6 6 L 18 18 M 18 6 L 6 18"" StrokeThickness=""1.8""
                  Stroke=""{Binding Foreground, RelativeSource={RelativeSource AncestorType=Button}}""/>
          </Viewbox>
        </Button>
        <ToggleButton x:Name=""PinButton"" Width=""27"" Height=""27"" Margin=""4,0,0,0"" Cursor=""Hand"">
          <ToggleButton.Template>
            <ControlTemplate TargetType=""ToggleButton"">
              <Border x:Name=""PinSurface"" CornerRadius=""5"" BorderThickness=""1"" BorderBrush=""Transparent"" Background=""Transparent"">
                <Canvas Width=""24"" Height=""24"" HorizontalAlignment=""Center"" VerticalAlignment=""Center"">
                  <Path x:Name=""PinIcon"" Data=""M 9,5 H 15 M 10,5 V 10 L 8,13 V 14 H 16 V 13 L 14,10 V 5 M 12,14 V 19""
                        Stroke=""{TemplateBinding Foreground}"" StrokeThickness=""1.5"" StrokeLineJoin=""Round""
                        StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round"">
                    <Path.RenderTransform><RotateTransform Angle=""45"" CenterX=""12"" CenterY=""12""/></Path.RenderTransform>
                  </Path>
                </Canvas>
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property=""IsMouseOver"" Value=""True"">
                  <Setter TargetName=""PinSurface"" Property=""Background"" Value=""{Binding Background, RelativeSource={RelativeSource TemplatedParent}}""/>
                </Trigger>
                <Trigger Property=""IsChecked"" Value=""True"">
                  <Setter TargetName=""PinSurface"" Property=""Background"" Value=""{Binding Background, RelativeSource={RelativeSource TemplatedParent}}""/>
                  <Setter TargetName=""PinSurface"" Property=""BorderBrush"" Value=""{Binding BorderBrush, RelativeSource={RelativeSource TemplatedParent}}""/>
                  <Setter TargetName=""PinIcon"" Property=""Stroke"" Value=""{Binding BorderBrush, RelativeSource={RelativeSource TemplatedParent}}""/>
                  <Setter TargetName=""PinIcon"" Property=""RenderTransform""><Setter.Value><RotateTransform Angle=""0""/></Setter.Value></Setter>
                </Trigger>
                <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                  <Setter TargetName=""PinSurface"" Property=""BorderBrush"" Value=""{Binding BorderBrush, RelativeSource={RelativeSource TemplatedParent}}""/>
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
          </ToggleButton.Template>
        </ToggleButton>
      </StackPanel>
    </Grid>
  </Border>
</Window>";

    [STAThread]
    private static void Main(string[] args)
    {
        Console.SetIn(new StreamReader(Console.OpenStandardInput(), Encoding.UTF8));
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        bool dark = args.Length > 0 && args[0] == "dark";
        bool controlled = args.Length > 3 && args[3] == "--controlled";
        int parentId;
        int.TryParse(args.Length > 4 ? args[4] : "", out parentId);
        var window = (Window)XamlReader.Parse(Layout);
        window.WindowStartupLocation = controlled ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen;
        window.ShowActivated = !controlled;
        var surface = (Border)window.FindName("Surface");
        var closeButton = (Button)window.FindName("CloseButton");
        var pinButton = (ToggleButton)window.FindName("PinButton");
        var shell = (Grid)window.FindName("Shell");

        AutomationProperties.SetName(window, "\u4e2d\u8f6c\u7ad9");
        AutomationProperties.SetName(closeButton, "\u5173\u95ed");
        AutomationProperties.SetName(pinButton, "\u56fa\u5b9a\u60ac\u6d6e\u7a97");
        pinButton.ToolTip = "\u56fa\u5b9a\u60ac\u6d6e\u7a97";
        surface.Background = Brush(dark ? "#DB24252B" : "#DCF8F9FC");
        surface.BorderBrush = Brush(dark ? "#4CFFFFFF" : "#500F172A");
        closeButton.Foreground = Brush(dark ? "#FFF4F4F5" : "#FF20242C");
        var panel = new SupplierPanel(dark, args.Length > 1 ? args[1] : "", surface,
            window, args.Length > 2 ? args[2] : "");
        shell.Children.Insert(0, panel.View);
        var closeWhenOutside = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        bool anchorHovered = false;
        Func<bool> pinned = () => pinButton.IsChecked == true;
        bool dismissing = false;
        Action dismiss = () =>
        {
            if (dismissing || !window.IsVisible) return;
            dismissing = true;
            closeWhenOutside.Stop();
            anchorHovered = false;
            pinButton.IsChecked = false;
            if (panel.CacheUiEnabled) window.Hide();
            else window.Close();
            dismissing = false;
        };
        Action scheduleClose = () =>
        {
            closeWhenOutside.Stop();
            if (dismissing || !window.IsVisible || anchorHovered || window.IsMouseOver || pinned()) return;
            closeWhenOutside.Start();
        };
        pinButton.Checked += (sender, input) =>
        {
            pinButton.ToolTip = "\u53d6\u6d88\u56fa\u5b9a";
            closeWhenOutside.Stop();
        };
        pinButton.Unchecked += (sender, input) =>
        {
            pinButton.ToolTip = "\u56fa\u5b9a\u60ac\u6d6e\u7a97";
            scheduleClose();
        };
        closeWhenOutside.Tick += (sender, input) =>
        {
            closeWhenOutside.Stop();
            if (!anchorHovered && !window.IsMouseOver && !pinned()) dismiss();
        };
        window.MouseEnter += (sender, input) =>
        {
            closeWhenOutside.Stop();
        };
        window.MouseLeave += (sender, input) =>
        {
            scheduleClose();
        };
        window.Deactivated += (sender, input) =>
        {
            if (!pinned()) dismiss();
        };

        surface.MouseLeftButtonDown += (sender, input) =>
        {
            if (input.LeftButton == MouseButtonState.Pressed &&
                (input.OriginalSource == surface || input.OriginalSource == shell))
                window.DragMove();
        };
        panel.DragArea.MouseLeftButtonDown += (sender, input) =>
        {
            if (!input.Handled && input.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };
        closeButton.Click += (sender, input) => dismiss();
        window.PreviewKeyDown += (sender, input) =>
        {
            if (input.Key == Key.Escape)
                dismiss();
        };
        window.SourceInitialized += (sender, input) =>
        {
            panel.RestoreSize();
            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            source.AddHook(delegate(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                const int nonClientHitTest = 0x0084;
                if (message != nonClientHitTest)
                    return IntPtr.Zero;

                var packed = lParam.ToInt64();
                var point = window.PointFromScreen(new Point((short)packed, (short)(packed >> 16)));
                int edge = ResizeEdge(point, window.ActualWidth, window.ActualHeight);
                handled = edge != 0;
                return new IntPtr(edge);
            });
        };
        if (!controlled)
            window.ContentRendered += (sender, input) => Console.Out.WriteLine("ready");
        window.Closed += (sender, input) =>
        {
            closeWhenOutside.Stop();
            panel.Dispose();
        };

        if (controlled)
        {
            application.MainWindow = window;
            new WindowInteropHelper(window).EnsureHandle();
            Console.Out.WriteLine("ready");
        }
        var lifetime = controlled && parentId > 0 ? new WindowLifetime(parentId, () =>
            window.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(window.Close))) : null;
        Task.Run(() => ReadCommands(window, panel, lifetime, message =>
        {
            if (message.type == "trigger")
            {
                if (pinned())
                {
                    if (message.togglePin) dismiss();
                    return;
                }
                if (message.anchor == null) return;
                anchorHovered = true;
                pinButton.IsChecked = message.togglePin;
                closeWhenOutside.Stop();
                window.Left = message.anchor.left;
                window.Top = message.anchor.top;
                if (!window.IsVisible) window.Show();
            }
            else if (message.type == "anchorHover")
            {
                anchorHovered = message.hovered;
                if (anchorHovered) closeWhenOutside.Stop();
                else scheduleClose();
            }
        }));
        if (controlled) application.Run();
        else application.Run(window);
        if (lifetime != null) lifetime.Dispose();
    }

    private static Brush Brush(string hex)
    {
        return (Brush)new BrushConverter().ConvertFromString(hex);
    }

    private static int ResizeEdge(Point point, double width, double height)
    {
        const double grip = 7;
        if (point.X < 0 || point.X >= width || point.Y < 0 || point.Y >= height)
            return 0;

        bool left = point.X < grip;
        bool right = point.X >= width - grip;
        if (point.Y < grip)
            return left ? 13 : right ? 14 : 12; // HTTOPLEFT, HTTOPRIGHT, HTTOP
        if (point.Y >= height - grip)
            return left ? 16 : right ? 17 : 15; // HTBOTTOMLEFT, HTBOTTOMRIGHT, HTBOTTOM
        return left ? 10 : right ? 11 : 0; // HTLEFT, HTRIGHT
    }

    private static void ReadCommands(Window window, SupplierPanel panel, WindowLifetime lifetime,
        Action<SupplierPanel.Message> handleWindowMessage)
    {
        // Pipe EOF closes the panel when Codex++ stops the background extension.
        var json = new JavaScriptSerializer();
        try
        {
            string command;
            while ((command = Console.In.ReadLine()) != null)
            {
                if (lifetime != null && lifetime.IsStopping) break;
                SupplierPanel.Message message;
                try { message = json.Deserialize<SupplierPanel.Message>(command); }
                catch (ArgumentException) { continue; }
                catch (InvalidOperationException) { continue; }
                if (message == null) continue;
                if (message.type == "lease")
                {
                    if (lifetime != null) lifetime.Renew(message.background);
                    continue;
                }
                var line = command;
                window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    panel.Receive(line, handleWindowMessage);
                }));
            }
        }
        catch (IOException) { }

        if (lifetime != null) lifetime.RequestShutdown();
        else window.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(window.Close));
    }
}
