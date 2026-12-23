using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ImaraBankATM.Models;

namespace ImaraBankATM.Views;

public partial class ReceiptDialog : Window
{
    private readonly ReceiptData _receipt;
    private readonly DispatcherTimer _copyResetTimer;

    public ReceiptDialog(ReceiptData receipt, string? dialogTitle = null)
    {
        InitializeComponent();
        _receipt = receipt;

        TxtTitle.Text = string.IsNullOrWhiteSpace(dialogTitle) ? receipt.TransactionType : dialogTitle;
        TxtSubtitle.Text = $"Imara Bank Kenya  ·  {receipt.Timestamp}";
        TxtRefBadge.Text = receipt.ReferenceCode;
        TxtReceiptBody.Text = receipt.FormattedText;
        TxtFilePath.Text = $"Saved: {receipt.SavedFilePath}";
        TxtFilePath.ToolTip = receipt.SavedFilePath;

        _copyResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _copyResetTimer.Tick += (_, _) =>
        {
            _copyResetTimer.Stop();
            BtnCopy.Content = "Copy Receipt";
        };
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_receipt.FormattedText);
            BtnCopy.Content = "✓ Copied";
            _copyResetTimer.Stop();
            _copyResetTimer.Start();
        }
        catch
        {
            BtnCopy.Content = "Copy Failed";
        }
    }

    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string? folder = Path.GetDirectoryName(_receipt.SavedFilePath);
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", folder)
                {
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // Ignore shell launch errors in restricted environments
        }
    }

    private void BtnDone_Click(object sender, RoutedEventArgs e)
    {
        _copyResetTimer.Stop();
        Close();
    }
}
