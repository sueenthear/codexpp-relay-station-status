using System;
using System.IO;
using System.Text;
using System.Windows.Interop;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
      <Button x:Name=""CloseButton"" HorizontalAlignment=""Right"" VerticalAlignment=""Top""
              Width=""27"" Height=""27"" Margin=""0,8,8,0"" Background=""Transparent"" BorderThickness=""0"" Cursor=""Hand"">
        <Viewbox Width=""14"" Height=""14"">
          <Path Data=""M 6 6 L 18 18 M 18 6 L 6 18"" StrokeThickness=""1.8""
                Stroke=""{Binding Foreground, RelativeSource={RelativeSource AncestorType=Button}}""/>
        </Viewbox>
      </Button>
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
        var window = (Window)XamlReader.Parse(Layout);
        window.WindowStartupLocation = controlled ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen;
        window.ShowActivated = !controlled;
        var surface = (Border)window.FindName("Surface");
        var closeButton = (Button)window.FindName("CloseButton");
        var shell = (Grid)window.FindName("Shell");

        AutomationProperties.SetName(window, "\u4e2d\u8f6c\u7ad9");
        AutomationProperties.SetName(closeButton, "\u5173\u95ed");
        surface.Background = Brush(dark ? "#DB24252B" : "#DCF8F9FC");
        surface.BorderBrush = Brush(dark ? "#4CFFFFFF" : "#500F172A");
        closeButton.Foreground = Brush(dark ? "#FFF4F4F5" : "#FF20242C");
        var panel = new SupplierPanel(dark, args.Length > 1 ? args[1] : "", surface,
            window, args.Length > 2 ? args[2] : "");
        shell.Children.Insert(0, panel.View);
        var closeWhenOutside = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        bool anchorHovered = false;
        bool pinned = false;
        bool dismissing = false;
        Action dismiss = () =>
        {
            if (dismissing || !window.IsVisible) return;
            dismissing = true;
            closeWhenOutside.Stop();
            pinned = false;
            anchorHovered = false;
            if (panel.CacheUiEnabled) window.Hide();
            else window.Close();
            dismissing = false;
        };
        Action scheduleClose = () =>
        {
            closeWhenOutside.Stop();
            if (dismissing || !window.IsVisible || anchorHovered || window.IsMouseOver || pinned) return;
            closeWhenOutside.Start();
        };
        closeWhenOutside.Tick += (sender, input) =>
        {
            closeWhenOutside.Stop();
            if (!anchorHovered && !window.IsMouseOver && !pinned) dismiss();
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
            if (!pinned) dismiss();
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
        Task.Run(() => ReadCommands(window, panel, message =>
        {
            if (message.type == "trigger")
            {
                if (pinned)
                {
                    if (message.togglePin) dismiss();
                    return;
                }
                if (message.anchor == null) return;
                pinned = message.togglePin;
                anchorHovered = true;
                closeWhenOutside.Stop();
                window.Left = message.anchor.right - window.Width;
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

    private static void ReadCommands(Window window, SupplierPanel panel, Action<SupplierPanel.Message> handleWindowMessage)
    {
        // Pipe EOF closes the panel when Codex++ stops the background extension.
        try
        {
            string command;
            while ((command = Console.In.ReadLine()) != null)
            {
                var line = command;
                window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    panel.Receive(line, handleWindowMessage);
                }));
            }
        }
        catch (IOException) { }

        window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(window.Close));
    }
}
