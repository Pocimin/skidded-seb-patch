/*
 * Auto-answerer overlay - bundled into the SEB client process (3.10.2 fork builds).
 * Auto-sizes to the answer text and stays tucked in the bottom-right corner.
 */
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SafeExamBrowser.Client.AutoAnswerer
{
	internal class AutoAnswererOverlay : Window
	{
		private const double MaxBoxWidth = 340;
		private const double MaxBoxHeight = 130;
		private const double MinBoxWidth = 22;
		private const double MinBoxHeight = 20;

		private readonly TextBlock resultText = new TextBlock
		{
			TextAlignment = TextAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			FontFamily = new FontFamily("Arial"),
			FontSize = 12,
			FontWeight = FontWeights.Bold,
			Foreground = new SolidColorBrush(Color.FromRgb(120, 255, 120)),
			TextWrapping = TextWrapping.Wrap,
			TextTrimming = TextTrimming.WordEllipsis,
			Padding = new Thickness(4)
		};

		private readonly DispatcherTimer hideTimer;

		public AutoAnswererOverlay()
		{
			WindowStyle = WindowStyle.None;
			AllowsTransparency = true;
			Background = new SolidColorBrush(Color.FromArgb(235, 18, 18, 18));
			Topmost = true;
			ShowInTaskbar = false;
			ShowActivated = false;
			ResizeMode = ResizeMode.NoResize;
			SizeToContent = SizeToContent.WidthAndHeight;
			MaxWidth = MaxBoxWidth;
			MaxHeight = MaxBoxHeight;
			MinWidth = MinBoxWidth;
			MinHeight = MinBoxHeight;
			Content = resultText;
			Opacity = 0.0;

			hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
			hideTimer.Tick += (s, e) =>
			{
				hideTimer.Stop();
				Opacity = 0.0;
				resultText.Text = "";
			};
		}

		public void ShowResult(string text)
		{
			resultText.Text = text;
			Opacity = 1.0;
			Show();

			// Let the layout expand to the text, then re-anchor bottom-right (lifted above the taskbar).
			UpdateLayout();
			Left = SystemParameters.WorkArea.Right - ActualWidth - 8;
			Top = SystemParameters.WorkArea.Bottom - ActualHeight - 46;

			hideTimer.Stop();
			hideTimer.Start();
		}

		public void SetVisible(bool visible)
		{
			Opacity = visible ? 1.0 : 0.0;
		}
	}
}