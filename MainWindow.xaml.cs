using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ImaraBankATM.Data;
using ImaraBankATM.Models;
using ImaraBankATM.Views;

namespace ImaraBankATM;

public partial class MainWindow : Window
{
    private const int InactivityTimeoutSeconds = 60;
    private const int MaxFailedPinAttempts = 3;

    private static readonly Regex DigitsOnlyRegex = new("^[0-9]+$");
    private static readonly Regex AmountInputRegex = new("^[0-9.]+$");

    private BankAccount? _currentAccount;
    private string _enteredPin = string.Empty;
    private int _failedPinAttempts;
    private int _remainingIdleSeconds = InactivityTimeoutSeconds;
    private bool _isBalanceHidden;
    private string _activeStatementFilter = "ALL";
    private ReceiptDialog? _activeReceiptDialog;

    private readonly DispatcherTimer _inactivityTimer;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _toastTimer;

    private static readonly SolidColorBrush BrushDotIdleBg = new(Color.FromRgb(9, 21, 16));
    private static readonly SolidColorBrush BrushDotIdleBorder = new(Color.FromRgb(38, 75, 59));
    private static readonly SolidColorBrush BrushDotActiveBg = new(Color.FromRgb(22, 60, 44));
    private static readonly SolidColorBrush BrushDotActiveBorder = new(Color.FromRgb(234, 179, 8));

    private static readonly SolidColorBrush BrushSuccessBg = new(Color.FromArgb(34, 0, 168, 107));
    private static readonly SolidColorBrush BrushSuccessBorder = new(Color.FromRgb(0, 168, 107));
    private static readonly SolidColorBrush BrushSuccessText = new(Color.FromRgb(46, 229, 157));

    private static readonly SolidColorBrush BrushWarningBg = new(Color.FromArgb(34, 234, 179, 8));
    private static readonly SolidColorBrush BrushWarningBorder = new(Color.FromRgb(234, 179, 8));
    private static readonly SolidColorBrush BrushWarningText = new(Color.FromRgb(245, 199, 76));

    private static readonly SolidColorBrush BrushDangerBg = new(Color.FromArgb(38, 229, 72, 77));
    private static readonly SolidColorBrush BrushDangerBorder = new(Color.FromRgb(229, 72, 77));
    private static readonly SolidColorBrush BrushDangerText = new(Color.FromRgb(255, 133, 137));

    private static readonly SolidColorBrush BrushNeutralBg = new(Color.FromRgb(10, 25, 19));
    private static readonly SolidColorBrush BrushNeutralBorder = new(Color.FromRgb(29, 59, 46));
    private static readonly SolidColorBrush BrushNeutralText = new(Color.FromRgb(155, 181, 168));

    public MainWindow()
    {
        InitializeComponent();

        _inactivityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _inactivityTimer.Tick += InactivityTimer_Tick;

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateTerminalClock();

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBanner.Visibility = Visibility.Collapsed;
        };

        LoadBackgroundImage();
        UpdateTerminalClock();
        _clockTimer.Start();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        InputManager.Current.PreProcessInput += OnGlobalPreProcessInput;
        UpdatePinDots();
    }

    private void Window_Closed(object sender, EventArgs e)
    {
        InputManager.Current.PreProcessInput -= OnGlobalPreProcessInput;
        _inactivityTimer.Stop();
        _clockTimer.Stop();
        _toastTimer.Stop();
    }

    private void LoadBackgroundImage()
    {
        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, "Assets", "background.jpg"),
            Path.Combine(Directory.GetCurrentDirectory(), "Assets", "background.jpg")
        };

        foreach (string path in candidates)
        {
            if (!File.Exists(path)) continue;
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                HeroBgImage.Source = bitmap;
                return;
            }
            catch
            {
                // Keep dark emerald gradient if image cannot be decoded
            }
        }
    }

    private void UpdateTerminalClock()
    {
        TxtTerminalClock.Text = DateTime.Now.ToString("dd MMM yyyy  ·  HH:mm:ss");
    }

    // =========================================================================
    // GLOBAL 60-SECOND INACTIVITY ENGINE
    // =========================================================================
    private void OnGlobalPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (_currentAccount == null) return;

        var inputEvent = e.StagingItem.Input;
        if (inputEvent is MouseEventArgs or KeyEventArgs)
        {
            if (_remainingIdleSeconds != InactivityTimeoutSeconds)
            {
                ResetInactivityCountdown();
            }
        }
    }

    private void ResetInactivityCountdown()
    {
        _remainingIdleSeconds = InactivityTimeoutSeconds;
        UpdateIdleBadgeUi();
    }

    private void InactivityTimer_Tick(object? sender, EventArgs e)
    {
        if (_currentAccount == null)
        {
            _inactivityTimer.Stop();
            return;
        }

        _remainingIdleSeconds--;
        UpdateIdleBadgeUi();

        if (_remainingIdleSeconds <= 0)
        {
            _inactivityTimer.Stop();
            string accountNo = _currentAccount.AccountNumber;
            DatabaseManager.LogSecurityEvent("AUTO SIGN-OUT (60S INACTIVITY)", accountNo);

            _activeReceiptDialog?.Close();
            _activeReceiptDialog = null;

            SignOutToLockScreen(
                "Session timed out after 60 seconds of inactivity. Re-enter your PIN to continue.",
                ToastLevel.Warning);
        }
    }

    private void UpdateIdleBadgeUi()
    {
        TxtIdleCountdown.Text = $"AUTO-LOCK {_remainingIdleSeconds}s";
        if (_remainingIdleSeconds <= 10)
        {
            IdleBadgeBorder.Background = BrushDangerBg;
            IdleBadgeBorder.BorderBrush = BrushDangerBorder;
            TxtIdleCountdown.Foreground = BrushDangerText;
        }
        else if (_remainingIdleSeconds <= 20)
        {
            IdleBadgeBorder.Background = BrushWarningBg;
            IdleBadgeBorder.BorderBrush = BrushWarningBorder;
            TxtIdleCountdown.Foreground = BrushWarningText;
        }
        else
        {
            IdleBadgeBorder.Background = BrushSuccessBg;
            IdleBadgeBorder.BorderBrush = BrushSuccessBorder;
            TxtIdleCountdown.Foreground = BrushSuccessText;
        }
    }

    // =========================================================================
    // LOCK SCREEN & PIN AUTHENTICATION
    // =========================================================================
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (HeroPinScreen.Visibility != Visibility.Visible) return;

        if (e.Key >= Key.D0 && e.Key <= Key.D9)
        {
            AppendPinDigit(((int)(e.Key - Key.D0)).ToString());
            e.Handled = true;
        }
        else if (e.Key >= Key.NumPad0 && e.Key <= Key.NumPad9)
        {
            AppendPinDigit(((int)(e.Key - Key.NumPad0)).ToString());
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            RemoveLastPinDigit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ClearEnteredPin();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ValidatePinAndLogin();
            e.Handled = true;
        }
    }

    private void BtnKeypadDigit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string digit)
        {
            AppendPinDigit(digit);
        }
    }

    private void BtnPinBackspace_Click(object sender, RoutedEventArgs e) => RemoveLastPinDigit();
    private void BtnKeypadClear_Click(object sender, RoutedEventArgs e) => ClearEnteredPin();
    private void BtnKeypadEnter_Click(object sender, RoutedEventArgs e) => ValidatePinAndLogin();

    private void AppendPinDigit(string digit)
    {
        if (_failedPinAttempts >= MaxFailedPinAttempts) return;
        if (_enteredPin.Length >= 4) return;

        _enteredPin += digit;
        UpdatePinDots();
    }

    private void RemoveLastPinDigit()
    {
        if (_enteredPin.Length == 0) return;
        _enteredPin = _enteredPin[..^1];
        UpdatePinDots();
    }

    private void ClearEnteredPin()
    {
        _enteredPin = string.Empty;
        UpdatePinDots();
    }

    private void UpdatePinDots()
    {
        Border[] boxes = { PinDot0, PinDot1, PinDot2, PinDot3 };
        TextBlock[] texts = { PinDotText0, PinDotText1, PinDotText2, PinDotText3 };

        for (int i = 0; i < 4; i++)
        {
            bool filled = i < _enteredPin.Length;
            boxes[i].Background = filled ? BrushDotActiveBg : BrushDotIdleBg;
            boxes[i].BorderBrush = filled ? BrushDotActiveBorder : BrushDotIdleBorder;
            texts[i].Text = filled ? "●" : string.Empty;
        }
    }

    private void SetPinFeedback(string message, ToastLevel level)
    {
        TxtPinFeedback.Text = message;
        switch (level)
        {
            case ToastLevel.Danger:
                PinFeedbackBorder.Background = BrushDangerBg;
                PinFeedbackBorder.BorderBrush = BrushDangerBorder;
                TxtPinFeedback.Foreground = BrushDangerText;
                break;
            case ToastLevel.Warning:
                PinFeedbackBorder.Background = BrushWarningBg;
                PinFeedbackBorder.BorderBrush = BrushWarningBorder;
                TxtPinFeedback.Foreground = BrushWarningText;
                break;
            case ToastLevel.Success:
                PinFeedbackBorder.Background = BrushSuccessBg;
                PinFeedbackBorder.BorderBrush = BrushSuccessBorder;
                TxtPinFeedback.Foreground = BrushSuccessText;
                break;
            default:
                PinFeedbackBorder.Background = BrushNeutralBg;
                PinFeedbackBorder.BorderBrush = BrushNeutralBorder;
                TxtPinFeedback.Foreground = BrushNeutralText;
                break;
        }
    }

    private void ValidatePinAndLogin()
    {
        if (_failedPinAttempts >= MaxFailedPinAttempts)
        {
            DatabaseManager.LogSecurityEvent("CARD LOCKED - 3 FAILED ATTEMPTS");
            SetPinFeedback("ATM CARD LOCKED: 3 failed PIN attempts. Restart terminal.", ToastLevel.Danger);
            return;
        }

        if (_enteredPin.Length != 4)
        {
            SetPinFeedback("Please enter all 4 digits of your ATM PIN.", ToastLevel.Warning);
            return;
        }

        var account = DatabaseManager.AuthenticateByPinOnly(_enteredPin);
        if (account != null)
        {
            _failedPinAttempts = 0;
            _currentAccount = account;
            _isBalanceHidden = false;
            ClearEnteredPin();

            HeroPinScreen.Visibility = Visibility.Collapsed;
            AtmWorkspaceScreen.Visibility = Visibility.Visible;
            ToastBanner.Visibility = Visibility.Collapsed;

            NavOverview.IsChecked = true;
            ShowWorkspaceView(ViewOverview);
            RefreshAccountDashboard();

            ResetInactivityCountdown();
            _inactivityTimer.Start();
            return;
        }

        _failedPinAttempts++;
        DatabaseManager.LogSecurityEvent($"FAILED PIN ATTEMPT ({_failedPinAttempts} OF {MaxFailedPinAttempts})");
        ClearEnteredPin();

        if (_failedPinAttempts >= MaxFailedPinAttempts)
        {
            DatabaseManager.LogSecurityEvent("CARD LOCKED - 3 FAILED ATTEMPTS");
            SetPinFeedback("ATM CARD LOCKED: 3 incorrect PIN attempts. Restart terminal.", ToastLevel.Danger);
        }
        else
        {
            SetPinFeedback(
                $"Incorrect 4-digit PIN · Attempt {_failedPinAttempts} of {MaxFailedPinAttempts}.",
                ToastLevel.Danger);
        }
    }

    private void SignOutToLockScreen(string? feedbackMessage = null, ToastLevel level = ToastLevel.Neutral)
    {
        _inactivityTimer.Stop();
        _toastTimer.Stop();
        _currentAccount = null;
        ClearEnteredPin();
        ClearTransactionInputs();

        AtmWorkspaceScreen.Visibility = Visibility.Collapsed;
        HeroPinScreen.Visibility = Visibility.Visible;
        ToastBanner.Visibility = Visibility.Collapsed;

        SetPinFeedback(
            feedbackMessage ?? "Ready for PIN entry. Maximum 3 attempts before lockout.",
            level);
    }

    private void BtnEjectCard_Click(object sender, RoutedEventArgs e)
    {
        if (_currentAccount != null)
        {
            DatabaseManager.LogSecurityEvent("CARD EJECTED BY USER", _currentAccount.AccountNumber);
        }
        SignOutToLockScreen("Card ejected safely. Thank you for banking with Imara Bank Kenya.", ToastLevel.Success);
    }

    // =========================================================================
    // NAVIGATION & DASHBOARD REFRESH
    // =========================================================================
    private void NavButton_Checked(object sender, RoutedEventArgs e)
    {
        if (ViewOverview == null || _currentAccount == null) return;

        if (NavOverview.IsChecked == true) ShowWorkspaceView(ViewOverview);
        else if (NavDeposit.IsChecked == true) ShowWorkspaceView(ViewDeposit);
        else if (NavWithdraw.IsChecked == true) ShowWorkspaceView(ViewWithdraw);
        else if (NavTransfer.IsChecked == true) ShowWorkspaceView(ViewTransfer);
        else if (NavStatement.IsChecked == true)
        {
            ShowWorkspaceView(ViewStatement);
            RefreshStatementList();
        }
        else if (NavSecurity.IsChecked == true)
        {
            ShowWorkspaceView(ViewSecurity);
            RefreshSecurityBanner();
        }
    }

    private void ShowWorkspaceView(UIElement target)
    {
        ViewOverview.Visibility = Visibility.Collapsed;
        ViewDeposit.Visibility = Visibility.Collapsed;
        ViewWithdraw.Visibility = Visibility.Collapsed;
        ViewTransfer.Visibility = Visibility.Collapsed;
        ViewStatement.Visibility = Visibility.Collapsed;
        ViewSecurity.Visibility = Visibility.Collapsed;

        target.Visibility = Visibility.Visible;
        RefreshAccountDashboard();
    }

    private void RefreshAccountDashboard()
    {
        if (_currentAccount == null) return;

        var fresh = DatabaseManager.GetAccount(_currentAccount.AccountNumber);
        if (fresh == null) return;
        _currentAccount = fresh;

        TxtTopInitials.Text = _currentAccount.Initials;
        TxtTopCustomerName.Text = _currentAccount.FullName;
        TxtTopAccountNumber.Text = $"A/C {_currentAccount.AccountNumber}";

        TxtOverviewAccountMeta.Text = $"{_currentAccount.FullName}  ·  Account No: {_currentAccount.AccountNumber}";
        TxtVirtualCardNo.Text = _currentAccount.SpacedMaskedCard;
        TxtVirtualCardHolder.Text = _currentAccount.FullName;

        UpdateBalancePrivacyDisplay();

        var stats = DatabaseManager.GetAccountStats(_currentAccount.AccountNumber);
        TxtStatDeposits.Text = $"KES {stats.TotalDeposits:N2}";
        TxtStatOutflows.Text = $"KES {stats.TotalOutflows:N2}";
        TxtStatCount.Text = stats.TransactionCount.ToString();

        RecentActivityList.ItemsSource = DatabaseManager.GetTransactions(_currentAccount.AccountNumber, 5, "ALL");
        RefreshStatementList();
        RefreshSecurityBanner();
    }

    private void UpdateBalancePrivacyDisplay()
    {
        if (_currentAccount == null) return;
        TxtHeroBalance.Text = _isBalanceHidden
            ? "KES •••,•••.••"
            : $"KES {_currentAccount.Balance:N2}";
        BtnToggleBalancePrivacy.Content = _isBalanceHidden ? "Show Balance" : "Hide Balance";
    }

    private void RefreshSecurityBanner()
    {
        if (_currentAccount == null) return;
        if (_currentAccount.IsDefaultPin)
        {
            PinStatusBorder.Background = BrushWarningBg;
            PinStatusBorder.BorderBrush = BrushWarningBorder;
            TxtPinSecurityStatus.Foreground = BrushWarningText;
            TxtPinSecurityStatus.Text = "Recommendation: You are currently using a default demo PIN. Set a custom 4-digit PIN below for stronger security.";
        }
        else
        {
            PinStatusBorder.Background = BrushSuccessBg;
            PinStatusBorder.BorderBrush = BrushSuccessBorder;
            TxtPinSecurityStatus.Foreground = BrushSuccessText;
            TxtPinSecurityStatus.Text = "Secured: Your account is protected by a custom SHA-256 hashed 4-digit PIN.";
        }
    }

    private void BtnToggleBalancePrivacy_Click(object sender, RoutedEventArgs e)
    {
        _isBalanceHidden = !_isBalanceHidden;
        UpdateBalancePrivacyDisplay();
    }

    private void BtnQuickWithdrawNav_Click(object sender, RoutedEventArgs e)
    {
        NavWithdraw.IsChecked = true;
    }

    private void BtnOpenFullStatement_Click(object sender, RoutedEventArgs e)
    {
        NavStatement.IsChecked = true;
    }

    private void BtnPrintBalanceReceipt_Click(object sender, RoutedEventArgs e)
    {
        if (_currentAccount == null) return;
        var receipt = DatabaseManager.CreateBalanceInquiryReceipt(_currentAccount);
        RefreshAccountDashboard();
        ShowReceiptModal(receipt, "Official Balance Inquiry Receipt");
    }

    private void BtnPrintMiniStatement_Click(object sender, RoutedEventArgs e)
    {
        if (_currentAccount == null) return;
        var receipt = DatabaseManager.CreateMiniStatementReceipt(_currentAccount);
        RefreshAccountDashboard();
        ShowReceiptModal(receipt, "Official Mini-Statement Receipt");
    }

    private void ShowReceiptModal(ReceiptData receipt, string title)
    {
        _activeReceiptDialog?.Close();
        _activeReceiptDialog = new ReceiptDialog(receipt, title)
        {
            Owner = this
        };
        _activeReceiptDialog.ShowDialog();
        _activeReceiptDialog = null;
    }

    // =========================================================================
    // TOAST BANNER HELPERS
    // =========================================================================
    private enum ToastLevel { Neutral, Success, Warning, Danger }

    private void ShowToast(string title, string message, ToastLevel level)
    {
        TxtToastTitle.Text = title;
        TxtToastMessage.Text = message;

        switch (level)
        {
            case ToastLevel.Success:
                ToastBanner.Background = BrushSuccessBg;
                ToastBanner.BorderBrush = BrushSuccessBorder;
                TxtToastTitle.Foreground = BrushSuccessText;
                break;
            case ToastLevel.Warning:
                ToastBanner.Background = BrushWarningBg;
                ToastBanner.BorderBrush = BrushWarningBorder;
                TxtToastTitle.Foreground = BrushWarningText;
                break;
            case ToastLevel.Danger:
                ToastBanner.Background = BrushDangerBg;
                ToastBanner.BorderBrush = BrushDangerBorder;
                TxtToastTitle.Foreground = BrushDangerText;
                break;
            default:
                ToastBanner.Background = BrushNeutralBg;
                ToastBanner.BorderBrush = BrushNeutralBorder;
                TxtToastTitle.Foreground = BrushNeutralText;
                break;
        }

        ToastBanner.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void BtnDismissToast_Click(object sender, RoutedEventArgs e)
    {
        _toastTimer.Stop();
        ToastBanner.Visibility = Visibility.Collapsed;
    }

    // =========================================================================
    // INPUT FILTERS & TRANSACTION HANDLERS
    // =========================================================================
    private void DigitsOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !DigitsOnlyRegex.IsMatch(e.Text);
    }

    private void NumericAmount_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!AmountInputRegex.IsMatch(e.Text))
        {
            e.Handled = true;
            return;
        }

        if (e.Text == "." && sender is TextBox tb && tb.Text.Contains('.'))
        {
            e.Handled = true;
        }
    }

    private void ClearTransactionInputs()
    {
        TxtDepositAmount.Clear();
        TxtWithdrawAmount.Clear();
        TxtTransferRecipientAcc.Clear();
        TxtTransferAmount.Clear();
        PwdCurrentPin.Clear();
        PwdNewPin.Clear();
        PwdConfirmNewPin.Clear();
    }

    // Deposit
    private void BtnDepositQuick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string val)
            TxtDepositAmount.Text = val;
    }

    private void TxtDepositAmount_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_currentAccount == null) return;
        if (decimal.TryParse(TxtDepositAmount.Text.Trim(), out decimal amt) && amt > 0)
        {
            TxtDepositProjection.Text = $"Projected Balance: KES {_currentAccount.Balance + amt:N2}  (+KES {amt:N2})";
            TxtDepositProjection.Foreground = BrushSuccessText;
        }
        else
        {
            TxtDepositProjection.Text = "Projected Balance: Enter an amount above to preview.";
            TxtDepositProjection.Foreground = BrushNeutralText;
        }
    }

    private void BtnSubmitDeposit_Click(object sender, RoutedEventArgs e)
    {
        if (_currentAccount == null) return;

        if (!decimal.TryParse(TxtDepositAmount.Text.Trim(), out decimal amount))
        {
            ShowToast("Invalid Deposit Amount", "Please select or enter a valid numeric KES amount.", ToastLevel.Warning);
            return;
        }

        var result = DatabaseManager.Deposit(_currentAccount.AccountNumber, amount);
        if (result.Success)
        {
            TxtDepositAmount.Clear();
            RefreshAccountDashboard();
            ShowToast(result.Title, result.Message, ToastLevel.Success);
            if (result.Receipt != null) ShowReceiptModal(result.Receipt, result.Title);
            NavOverview.IsChecked = true;
        }
        else
        {
            ShowToast(result.Title, result.Message, ToastLevel.Danger);
        }
    }

    // Withdraw
    private void BtnWithdrawQuick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string val)
            TxtWithdrawAmount.Text = val;
    }

    private void TxtWithdrawAmount_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_currentAccount == null) return;
        string raw = TxtWithdrawAmount.Text.Trim();

        if (!decimal.TryParse(raw, out decimal amt) || amt <= 0)
        {
            WithdrawPreviewBorder.BorderBrush = BrushNeutralBorder;
            TxtWithdrawProjection.Text = "Enter a valid withdrawal amount to check eligibility.";
            TxtWithdrawProjection.Foreground = BrushNeutralText;
            return;
        }

        if (amt < 200)
        {
            WithdrawPreviewBorder.BorderBrush = BrushDangerBorder;
            TxtWithdrawProjection.Text = "Minimum ATM withdrawal is KES 200.00.";
            TxtWithdrawProjection.Foreground = BrushDangerText;
        }
        else if (amt > 40000)
        {
            WithdrawPreviewBorder.BorderBrush = BrushDangerBorder;
            TxtWithdrawProjection.Text = "Maximum ATM withdrawal is KES 40,000.00 per transaction.";
            TxtWithdrawProjection.Foreground = BrushDangerText;
        }
        else if (amt % 100 != 0)
        {
            WithdrawPreviewBorder.BorderBrush = BrushDangerBorder;
            TxtWithdrawProjection.Text = "Amount must be in multiples of KES 100 (e.g., 200, 500, 1,000).";
            TxtWithdrawProjection.Foreground = BrushDangerText;
        }
        else if (amt > _currentAccount.Balance)
        {
            WithdrawPreviewBorder.BorderBrush = BrushDangerBorder;
            TxtWithdrawProjection.Text = $"Insufficient funds. Available balance: KES {_currentAccount.Balance:N2}.";
            TxtWithdrawProjection.Foreground = BrushDangerText;
        }
        else
        {
            WithdrawPreviewBorder.BorderBrush = BrushSuccessBorder;
            TxtWithdrawProjection.Text = $"Eligible · Projected Remaining Balance: KES {_currentAccount.Balance - amt:N2}";
            TxtWithdrawProjection.Foreground = BrushSuccessText;
        }
    }

    private void BtnSubmitWithdraw_Click(object sender, RoutedEventArgs e)
    {
        if (_currentAccount == null) return;

        if (!decimal.TryParse(TxtWithdrawAmount.Text.Trim(), out decimal amount))
        {
            ShowToast("Invalid Withdrawal Amount", "Please select or enter a valid numeric KES amount.", ToastLevel.Warning);
            return;
        }

        var result = DatabaseManager.Withdraw(_currentAccount.AccountNumber, amount);
        if (result.Success)
        {
            TxtWithdrawAmount.Clear();
            RefreshAccountDashboard();
            ShowToast(result.Title, result.Message, ToastLevel.Success);
            if (result.Receipt != null) ShowReceiptModal(result.Receipt, result.Title);
            NavOverview.IsChecked = true;
        }
        else
        {
            RefreshAccountDashboard();
            ShowToast(result.Title, result.Message, ToastLevel.Danger);
        }
    }

    // Transfer
    private void BtnTransferQuick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string val)
            TxtTransferAmount.Text = val;
    }

    private void TxtTransferRecipientAcc_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_currentAccount == null) return;
        string accNo = TxtTransferRecipientAcc.Text.Trim();

        if (string.IsNullOrEmpty(accNo))
        {
            RecipientStatusBorder.Background = BrushNeutralBg;
            RecipientStatusBorder.BorderBrush = BrushNeutralBorder;
            TxtRecipientStatus.Foreground = BrushNeutralText;
            TxtRecipientStatus.Text = "Enter a valid Imara Bank account number (e.g., 011094827101).";
            return;
        }

        if (accNo == _currentAccount.AccountNumber)
        {
            RecipientStatusBorder.Background = BrushWarningBg;
            RecipientStatusBorder.BorderBrush = BrushWarningBorder;
            TxtRecipientStatus.Foreground = BrushWarningText;
            TxtRecipientStatus.Text = "You cannot transfer funds to your own account.";
            return;
        }

        var target = DatabaseManager.GetAccount(accNo);
        if (target != null)
        {
            RecipientStatusBorder.Background = BrushSuccessBg;
            RecipientStatusBorder.BorderBrush = BrushSuccessBorder;
            TxtRecipientStatus.Foreground = BrushSuccessText;
            TxtRecipientStatus.Text = $"✓ Verified Recipient: {target.FullName}  (A/C {target.AccountNumber})";
        }
        else
        {
            RecipientStatusBorder.Background = BrushDangerBg;
            RecipientStatusBorder.BorderBrush = BrushDangerBorder;
            TxtRecipientStatus.Foreground = BrushDangerText;
            TxtRecipientStatus.Text = "No matching Imara Bank account found for that number.";
        }
    }

    private void TxtTransferAmount_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_currentAccount == null) return;
        if (decimal.TryParse(TxtTransferAmount.Text.Trim(), out decimal amt) && amt > 0)
        {
            if (amt > _currentAccount.Balance)
            {
                TxtTransferProjection.Text = $"Insufficient funds. Available balance: KES {_currentAccount.Balance:N2}.";
                TxtTransferProjection.Foreground = BrushDangerText;
            }
            else
            {
                TxtTransferProjection.Text = $"Projected Remaining Balance: KES {_currentAccount.Balance - amt:N2}  (-KES {amt:N2})";
                TxtTransferProjection.Foreground = BrushSuccessText;
            }
        }
        else
        {
            TxtTransferProjection.Text = "Projected Remaining Balance: Enter an amount above to preview.";
            TxtTransferProjection.Foreground = BrushNeutralText;
        }
    }

    private void BtnExecuteTransfer_Click(object sender, RoutedEventArgs e)
    {
        if (_currentAccount == null) return;

        if (!decimal.TryParse(TxtTransferAmount.Text.Trim(), out decimal amount))
        {
            ShowToast("Invalid Transfer Amount", "Please enter a valid numeric KES amount.", ToastLevel.Warning);
            return;
        }

        var result = DatabaseManager.TransferFunds(
            _currentAccount.AccountNumber,
            TxtTransferRecipientAcc.Text.Trim(),
            amount);

        if (result.Success)
        {
            TxtTransferRecipientAcc.Clear();
            TxtTransferAmount.Clear();
            RefreshAccountDashboard();
            ShowToast(result.Title, result.Message, ToastLevel.Success);
            if (result.Receipt != null) ShowReceiptModal(result.Receipt, result.Title);
            NavOverview.IsChecked = true;
        }
        else
        {
            RefreshAccountDashboard();
            ShowToast(result.Title, result.Message, ToastLevel.Danger);
        }
    }

    // Mini-Statement
    private void StatementFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string filter)
        {
            _activeStatementFilter = filter;
            RefreshStatementList();
        }
    }

    private void RefreshStatementList()
    {
        if (_currentAccount == null || StatementList == null) return;
        var records = DatabaseManager.GetTransactions(_currentAccount.AccountNumber, 50, _activeStatementFilter);
        StatementList.ItemsSource = records;
        TxtStatementEmpty.Visibility = records.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Change PIN
    private void BtnUpdatePin_Click(object sender, RoutedEventArgs e)
    {
        if (_currentAccount == null) return;

        string currentPin = PwdCurrentPin.Password.Trim();
        string newPin = PwdNewPin.Password.Trim();
        string confirmPin = PwdConfirmNewPin.Password.Trim();

        if (newPin != confirmPin)
        {
            ShowToast("PIN Mismatch", "Your new 4-digit PIN and confirmation PIN do not match.", ToastLevel.Warning);
            return;
        }

        var result = DatabaseManager.ChangePin(_currentAccount.AccountNumber, currentPin, newPin);
        if (result.Success)
        {
            PwdCurrentPin.Clear();
            PwdNewPin.Clear();
            PwdConfirmNewPin.Clear();
            RefreshAccountDashboard();
            ShowToast(result.Title, result.Message, ToastLevel.Success);
        }
        else
        {
            RefreshAccountDashboard();
            ShowToast(result.Title, result.Message, ToastLevel.Danger);
        }
    }
}
