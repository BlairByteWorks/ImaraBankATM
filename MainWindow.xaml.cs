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
using ImaraBankATM.Services;
using ImaraBankATM.Views;

namespace ImaraBankATM;

public partial class MainWindow : Window
{
    private const int InactivityTimeoutSeconds = 60;
    private const int MaxFailedPinAttempts = 3;

    private static readonly Regex DigitsOnlyRegex = new("^[0-9]+$");
    private static readonly Regex AmountInputRegex = new("^[0-9.]+$");

    private static readonly Geometry SunIconGeometry = Geometry.Parse(
        "M6.76,4.84L4.96,3.05L3.55,4.46L5.34,6.25L6.76,4.84z M4,10.5H1v2h3V10.5z M13,0.55h-2V3.5h2V0.55z M20.45,4.46l-1.41,-1.41l-1.79,1.79l1.41,1.41L20.45,4.46z M17.24,18.16l1.79,1.8l1.41,-1.41l-1.8,-1.79L17.24,18.16z M20,10.5v2h3v-2H20z M12,5.5c-3.31,0 -6,2.69 -6,6s2.69,6 6,6s6,-2.69 6,-6S15.31,5.5 12,5.5z M11,22.45h2V19.5h-2V22.45z M3.55,18.54l1.41,1.41l1.79,-1.8l-1.41,-1.41L3.55,18.54z");

    private static readonly Geometry MoonIconGeometry = Geometry.Parse(
        "M9.37,5.51C9.19,6.15 9.1,6.82 9.1,7.5c0,4.08 3.32,7.4 7.4,7.4c0.68,0 1.35,-0.09 1.99,-0.27C17.45,17.19 14.93,19 12,19c-3.86,0 -7,-3.14 -7,-7C5,9.07 6.81,6.55 9.37,5.51z M12,3c-4.97,0 -9,4.03 -9,9s4.03,9 9,9s9,-4.03 9,-9c0,-0.46 -0.04,-0.92 -0.1,-1.36c-0.98,1.37 -2.58,2.26 -4.4,2.26c-2.98,0 -5.4,-2.42 -5.4,-5.4c0,-1.81 0.89,-3.42 2.26,-4.4C12.92,3.04 12.46,3 12,3z");

    private BankAccount? _currentAccount;
    private string _enteredPin = string.Empty;
    private int _failedPinAttempts;
    private int _remainingIdleSeconds = InactivityTimeoutSeconds;
    private bool _isBalanceHidden;
    private string _activeStatementFilter = "ALL";
    private ReceiptDialog? _activeReceiptDialog;

    private string _currentPinFeedbackMessage = "Ready for PIN entry. Maximum 3 attempts before lockout.";
    private ToastLevel _currentPinFeedbackLevel = ToastLevel.Neutral;
    private string _currentToastTitle = string.Empty;
    private string _currentToastMessage = string.Empty;
    private ToastLevel _currentToastLevel = ToastLevel.Neutral;

    private readonly DispatcherTimer _inactivityTimer;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _toastTimer;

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

    private Brush Res(string key) => (Brush)FindResource(key);

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        InputManager.Current.PreProcessInput += OnGlobalPreProcessInput;
        ThemeManager.ThemeChanged += OnThemeChanged;
        UpdateThemeToggleButtons(ThemeManager.CurrentTheme);
        UpdatePinDots();
        ApplyPinFeedbackStyle();
    }

    private void Window_Closed(object sender, EventArgs e)
    {
        InputManager.Current.PreProcessInput -= OnGlobalPreProcessInput;
        ThemeManager.ThemeChanged -= OnThemeChanged;
        _inactivityTimer.Stop();
        _clockTimer.Stop();
        _toastTimer.Stop();
    }

    // =========================================================================
    // THEME SWITCHING
    // =========================================================================
    private void BtnToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        ThemeManager.ToggleTheme();
    }

    private void OnThemeChanged(AppTheme theme)
    {
        UpdateThemeToggleButtons(theme);
        UpdatePinDots();
        ApplyPinFeedbackStyle();
        UpdateIdleBadgeUi();
        RefreshSecurityBanner();
        if (ToastBanner.Visibility == Visibility.Visible)
        {
            ApplyToastStyle(_currentToastLevel);
        }
        UpdateDepositProjection();
        UpdateWithdrawProjection();
        UpdateTransferRecipientStatus();
        UpdateTransferProjection();
    }

    private void UpdateThemeToggleButtons(AppTheme theme)
    {
        bool isDark = theme == AppTheme.Dark;
        var icon = isDark ? SunIconGeometry : MoonIconGeometry;
        string label = isDark ? "Light Mode" : "Dark Mode";

        HeroThemeIcon.Data = icon;
        TxtHeroThemeLabel.Text = label;

        HeaderThemeIcon.Data = icon;
        TxtHeaderThemeLabel.Text = label;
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
                // Keep themed gradient scrim if image cannot be decoded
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
            IdleBadgeBorder.Background = Res("ToastDangerBgBrush");
            IdleBadgeBorder.BorderBrush = Res("ToastDangerBorderBrush");
            TxtIdleCountdown.Foreground = Res("ToastDangerTextBrush");
        }
        else if (_remainingIdleSeconds <= 20)
        {
            IdleBadgeBorder.Background = Res("ToastWarningBgBrush");
            IdleBadgeBorder.BorderBrush = Res("ToastWarningBorderBrush");
            TxtIdleCountdown.Foreground = Res("ToastWarningTextBrush");
        }
        else
        {
            IdleBadgeBorder.Background = Res("ToastSuccessBgBrush");
            IdleBadgeBorder.BorderBrush = Res("ToastSuccessBorderBrush");
            TxtIdleCountdown.Foreground = Res("ToastSuccessTextBrush");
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

        var idleBg = Res("PinDotIdleBgBrush");
        var idleBorder = Res("PinDotIdleBorderBrush");
        var activeBg = Res("PinDotActiveBgBrush");
        var activeBorder = Res("PinDotActiveBorderBrush");

        for (int i = 0; i < 4; i++)
        {
            bool filled = i < _enteredPin.Length;
            boxes[i].Background = filled ? activeBg : idleBg;
            boxes[i].BorderBrush = filled ? activeBorder : idleBorder;
            texts[i].Text = filled ? "●" : string.Empty;
        }
    }

    private void SetPinFeedback(string message, ToastLevel level)
    {
        _currentPinFeedbackMessage = message;
        _currentPinFeedbackLevel = level;
        ApplyPinFeedbackStyle();
    }

    private void ApplyPinFeedbackStyle()
    {
        TxtPinFeedback.Text = _currentPinFeedbackMessage;
        var (bg, border, text) = GetToastBrushes(_currentPinFeedbackLevel);
        PinFeedbackBorder.Background = bg;
        PinFeedbackBorder.BorderBrush = border;
        TxtPinFeedback.Foreground = text;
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
            PinStatusBorder.Background = Res("ToastWarningBgBrush");
            PinStatusBorder.BorderBrush = Res("ToastWarningBorderBrush");
            TxtPinSecurityStatus.Foreground = Res("ToastWarningTextBrush");
            TxtPinSecurityStatus.Text = "Recommendation: You are currently using a default demo PIN. Set a custom 4-digit PIN below for stronger security.";
        }
        else
        {
            PinStatusBorder.Background = Res("ToastSuccessBgBrush");
            PinStatusBorder.BorderBrush = Res("ToastSuccessBorderBrush");
            TxtPinSecurityStatus.Foreground = Res("ToastSuccessTextBrush");
            TxtPinSecurityStatus.Text = "Secured: Your account is protected by a custom SHA-256 hashed 4-digit PIN.";
        }
    }

    private void BtnToggleBalancePrivacy_Click(object sender, RoutedEventArgs e)
    {
        _isBalanceHidden = !_isBalanceHidden;
        UpdateBalancePrivacyDisplay();
    }

    private void BtnQuickWithdrawNav_Click(object sender, RoutedEventArgs e) => NavWithdraw.IsChecked = true;
    private void BtnOpenFullStatement_Click(object sender, RoutedEventArgs e) => NavStatement.IsChecked = true;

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

    private (Brush bg, Brush border, Brush text) GetToastBrushes(ToastLevel level) => level switch
    {
        ToastLevel.Success => (Res("ToastSuccessBgBrush"), Res("ToastSuccessBorderBrush"), Res("ToastSuccessTextBrush")),
        ToastLevel.Warning => (Res("ToastWarningBgBrush"), Res("ToastWarningBorderBrush"), Res("ToastWarningTextBrush")),
        ToastLevel.Danger => (Res("ToastDangerBgBrush"), Res("ToastDangerBorderBrush"), Res("ToastDangerTextBrush")),
        _ => (Res("ToastNeutralBgBrush"), Res("ToastNeutralBorderBrush"), Res("ToastNeutralTextBrush"))
    };

    private void ShowToast(string title, string message, ToastLevel level)
    {
        _currentToastTitle = title;
        _currentToastMessage = message;
        _currentToastLevel = level;
        ApplyToastStyle(level);

        ToastBanner.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void ApplyToastStyle(ToastLevel level)
    {
        TxtToastTitle.Text = _currentToastTitle;
        TxtToastMessage.Text = _currentToastMessage;
        var (bg, border, text) = GetToastBrushes(level);
        ToastBanner.Background = bg;
        ToastBanner.BorderBrush = border;
        TxtToastTitle.Foreground = text;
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

    private void TxtDepositAmount_TextChanged(object sender, TextChangedEventArgs e) => UpdateDepositProjection();

    private void UpdateDepositProjection()
    {
        if (_currentAccount == null) return;
        if (decimal.TryParse(TxtDepositAmount.Text.Trim(), out decimal amt) && amt > 0)
        {
            TxtDepositProjection.Text = $"Projected Balance: KES {_currentAccount.Balance + amt:N2}  (+KES {amt:N2})";
            TxtDepositProjection.Foreground = Res("ToastSuccessTextBrush");
        }
        else
        {
            TxtDepositProjection.Text = "Projected Balance: Enter an amount above to preview.";
            TxtDepositProjection.Foreground = Res("ToastNeutralTextBrush");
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

    private void TxtWithdrawAmount_TextChanged(object sender, TextChangedEventArgs e) => UpdateWithdrawProjection();

    private void UpdateWithdrawProjection()
    {
        if (_currentAccount == null) return;
        string raw = TxtWithdrawAmount.Text.Trim();

        if (!decimal.TryParse(raw, out decimal amt) || amt <= 0)
        {
            WithdrawPreviewBorder.BorderBrush = Res("ToastNeutralBorderBrush");
            TxtWithdrawProjection.Text = "Enter a valid withdrawal amount to check eligibility.";
            TxtWithdrawProjection.Foreground = Res("ToastNeutralTextBrush");
            return;
        }

        if (amt < 200)
        {
            WithdrawPreviewBorder.BorderBrush = Res("ToastDangerBorderBrush");
            TxtWithdrawProjection.Text = "Minimum ATM withdrawal is KES 200.00.";
            TxtWithdrawProjection.Foreground = Res("ToastDangerTextBrush");
        }
        else if (amt > 40000)
        {
            WithdrawPreviewBorder.BorderBrush = Res("ToastDangerBorderBrush");
            TxtWithdrawProjection.Text = "Maximum ATM withdrawal is KES 40,000.00 per transaction.";
            TxtWithdrawProjection.Foreground = Res("ToastDangerTextBrush");
        }
        else if (amt % 100 != 0)
        {
            WithdrawPreviewBorder.BorderBrush = Res("ToastDangerBorderBrush");
            TxtWithdrawProjection.Text = "Amount must be in multiples of KES 100 (e.g., 200, 500, 1,000).";
            TxtWithdrawProjection.Foreground = Res("ToastDangerTextBrush");
        }
        else if (amt > _currentAccount.Balance)
        {
            WithdrawPreviewBorder.BorderBrush = Res("ToastDangerBorderBrush");
            TxtWithdrawProjection.Text = $"Insufficient funds. Available balance: KES {_currentAccount.Balance:N2}.";
            TxtWithdrawProjection.Foreground = Res("ToastDangerTextBrush");
        }
        else
        {
            WithdrawPreviewBorder.BorderBrush = Res("ToastSuccessBorderBrush");
            TxtWithdrawProjection.Text = $"Eligible · Projected Remaining Balance: KES {_currentAccount.Balance - amt:N2}";
            TxtWithdrawProjection.Foreground = Res("ToastSuccessTextBrush");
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

    private void TxtTransferRecipientAcc_TextChanged(object sender, TextChangedEventArgs e) => UpdateTransferRecipientStatus();

    private void UpdateTransferRecipientStatus()
    {
        if (_currentAccount == null) return;
        string accNo = TxtTransferRecipientAcc.Text.Trim();

        if (string.IsNullOrEmpty(accNo))
        {
            RecipientStatusBorder.Background = Res("ToastNeutralBgBrush");
            RecipientStatusBorder.BorderBrush = Res("ToastNeutralBorderBrush");
            TxtRecipientStatus.Foreground = Res("ToastNeutralTextBrush");
            TxtRecipientStatus.Text = "Enter a valid Imara Bank account number (e.g., 011094827101).";
            return;
        }

        if (accNo == _currentAccount.AccountNumber)
        {
            RecipientStatusBorder.Background = Res("ToastWarningBgBrush");
            RecipientStatusBorder.BorderBrush = Res("ToastWarningBorderBrush");
            TxtRecipientStatus.Foreground = Res("ToastWarningTextBrush");
            TxtRecipientStatus.Text = "You cannot transfer funds to your own account.";
            return;
        }

        var target = DatabaseManager.GetAccount(accNo);
        if (target != null)
        {
            RecipientStatusBorder.Background = Res("ToastSuccessBgBrush");
            RecipientStatusBorder.BorderBrush = Res("ToastSuccessBorderBrush");
            TxtRecipientStatus.Foreground = Res("ToastSuccessTextBrush");
            TxtRecipientStatus.Text = $"✓ Verified Recipient: {target.FullName}  (A/C {target.AccountNumber})";
        }
        else
        {
            RecipientStatusBorder.Background = Res("ToastDangerBgBrush");
            RecipientStatusBorder.BorderBrush = Res("ToastDangerBorderBrush");
            TxtRecipientStatus.Foreground = Res("ToastDangerTextBrush");
            TxtRecipientStatus.Text = "No matching Imara Bank account found for that number.";
        }
    }

    private void TxtTransferAmount_TextChanged(object sender, TextChangedEventArgs e) => UpdateTransferProjection();

    private void UpdateTransferProjection()
    {
        if (_currentAccount == null) return;
        if (decimal.TryParse(TxtTransferAmount.Text.Trim(), out decimal amt) && amt > 0)
        {
            if (amt > _currentAccount.Balance)
            {
                TxtTransferProjection.Text = $"Insufficient funds. Available balance: KES {_currentAccount.Balance:N2}.";
                TxtTransferProjection.Foreground = Res("ToastDangerTextBrush");
            }
            else
            {
                TxtTransferProjection.Text = $"Projected Remaining Balance: KES {_currentAccount.Balance - amt:N2}  (-KES {amt:N2})";
                TxtTransferProjection.Foreground = Res("ToastSuccessTextBrush");
            }
        }
        else
        {
            TxtTransferProjection.Text = "Projected Remaining Balance: Enter an amount above to preview.";
            TxtTransferProjection.Foreground = Res("ToastNeutralTextBrush");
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
