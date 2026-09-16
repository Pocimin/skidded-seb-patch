/*
 * Auto-answerer overlay - bundled into the SEB client process (3.10.2 fork builds).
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
		private readonly TextBlock resultText = new TextBlock
		{
			TextAlignment = TextAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center,
			FontFamily = new FontFamily("Arial"),
			FontSize = 16,
			FontWeight = FontWeights.Bold,
			Foreground = new SolidColorBrush(Color.FromRgb(120, 255, 120)),
			TextWrapping = TextWrapping.Wrap,
			TextTrimming = TextTrimming.WordEllipsis,
			Padding = new Thickness(6)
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
			Width = 300;
			Height = 64;
			Left = SystemParameters.WorkArea.Right - Width - 12;
			Top = SystemParameters.WorkArea.Bottom - Height - 12;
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
			hideTimer.Stop();
			hideTimer.Start();
		}

		public void SetVisible(bool visible)
		{
			Opacity = visible ? 1.0 : 0.0;
		}
	}
}