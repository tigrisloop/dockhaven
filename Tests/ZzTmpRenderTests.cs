using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class ZzTmpRenderTests
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [Fact]
    public void Render()
    {
        var app = TestApplication.Ensure();
        Sta.Run(() =>
        {
            var rows = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x50, 0x55, 0x60)) };
            foreach (var code in new[] { "en", "ar", "tr" })
            {
                PendingTexts.Use(code);
                foreach (var title in new[] { "How to repair a phone screen - YouTube - Google Chrome", "Report (final)", "(3) Inbox", "\u062A\u0642\u0631\u064A\u0631 \u0627\u0644\u0634\u0647\u0631 (1)" })
                {
                    var text = UiText.Format("Pip_SourceClosed", PipHost.Short(title));
                    var hud = new VolumeHud();
                    var on = 1;
                    DwmSetWindowAttribute(new WindowInteropHelper(hud).EnsureHandle(), 13, ref on, sizeof(int));
                    hud.ShowMessage("IconPin", text);
                    Pump(500);
                    var surface = (FrameworkElement)hud.Content;
                    var shot = new RenderTargetBitmap((int)surface.ActualWidth + 40, (int)surface.ActualHeight + 40, 96, 96, PixelFormats.Pbgra32);
                    shot.Render(surface);
                    rows.Children.Add(new Image { Source = shot, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left });
                    var card = Widgets.Ui.Text(text, 14, FontWeights.SemiBold);
                    card.Foreground = Brushes.White;
                    card.Width = 220;
                    card.FontFamily = (FontFamily)app.Resources["InterfaceFont"];
                    rows.Children.Add(new Border { Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Black, Margin = new Thickness(20, 2, 0, 8),
                        Child = new Border { FlowDirection = UiText.Current.FlowDirection, Child = card } });
                    hud.Close();
                }
            }
            UiText.Current.SetLanguage(Models.AppLanguage.English);
            rows.Measure(new Size(900, 4000));
            rows.Arrange(new Rect(rows.DesiredSize));
            rows.UpdateLayout();
            var all = new RenderTargetBitmap(900, (int)rows.DesiredSize.Height, 96, 96, PixelFormats.Pbgra32);
            all.Render(rows);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(all));
            using var file = System.IO.File.Create(Environment.GetEnvironmentVariable("RENDER_OUT")!);
            png.Save(file);
        });
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
