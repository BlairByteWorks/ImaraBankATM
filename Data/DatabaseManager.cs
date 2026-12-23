using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ImaraBankATM.Models;
using ImaraBankATM.Services;
using Microsoft.Data.Sqlite;

namespace ImaraBankATM.Data;

public static class DatabaseManager
{
    private const string DefaultDbFileName = "imara_atm.db";
    private static string _dbPath = Path.Combine(AppContext.BaseDirectory, DefaultDbFileName);
    private static string? _receiptOutputDirectory;

    private static string ConnectionString => $"Data Source={_dbPath}";

    public static string DatabasePath => _dbPath;

    public static void InitializeDatabase(string? customDbPath = null, string? customReceiptDirectory = null)
    {
        _dbPath = string.IsNullOrWhiteSpace(customDbPath)
            ? Path.Combine(AppContext.BaseDirectory, DefaultDbFileName)
            : customDbPath;
        _receiptOutputDirectory = string.IsNullOrWhiteSpace(customReceiptDirectory)
            ? null
            : customReceiptDirectory;

        string? parentDir = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        using var conn = OpenConnection();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS Accounts (
                AccountNumber TEXT PRIMARY KEY,
                CardNumber TEXT NOT NULL UNIQUE,
                FullName TEXT NOT NULL,
                PinHash TEXT NOT NULL,
                Balance REAL NOT NULL,
                IsDefaultPin INTEGER NOT NULL DEFAULT 1
            );

            CREATE TABLE IF NOT EXISTS Transactions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ReferenceCode TEXT NOT NULL,
                AccountNumber TEXT NOT NULL,
                Type TEXT NOT NULL,
                Amount REAL NOT NULL,
                BalanceAfter REAL NOT NULL,
                Timestamp TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS AppSettings (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL
            );
        ";
        cmd.ExecuteNonQuery();

        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM Accounts;";
        long count = (long)(checkCmd.ExecuteScalar() ?? 0);

        if (count == 0)
        {
            SeedAccount(conn, "011094827100", "4539-8812-0041-9001", "WANJIKU KAMAU", "1234", 65400.00m);
            SeedAccount(conn, "011094827101", "4539-8812-0041-9002", "OTIENO OMONDI", "2580", 28500.00m);
            SeedAccount(conn, "011094827102", "4539-8812-0041-9003", "AMINA HASSAN", "4321", 142000.00m);
        }
    }

    public static string HashPin(string pin)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes("IMARA_ATM_PIN_" + pin));
        return Convert.ToHexString(bytes);
    }

    private static SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(ConnectionString);
        conn.Open();
        return conn;
    }

    private static string GenerateReferenceCode(string prefix = "IBK") =>
        prefix + DateTime.Now.ToString("MMddHHmmss") + Random.Shared.Next(10, 99);

    private static void SeedAccount(
        SqliteConnection conn,
        string accNo,
        string cardNo,
        string fullName,
        string rawPin,
        decimal openingBalance)
    {
        using var tx = conn.BeginTransaction();

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"
            INSERT INTO Accounts (AccountNumber, CardNumber, FullName, PinHash, Balance, IsDefaultPin)
            VALUES ($a, $c, $f, $p, $b, 1);
        ";
        cmd.Parameters.AddWithValue("$a", accNo);
        cmd.Parameters.AddWithValue("$c", cardNo);
        cmd.Parameters.AddWithValue("$f", fullName);
        cmd.Parameters.AddWithValue("$p", HashPin(rawPin));
        cmd.Parameters.AddWithValue("$b", (double)openingBalance);
        cmd.ExecuteNonQuery();

        InsertTransaction(conn, tx, accNo, "OPENING BALANCE", openingBalance, openingBalance);
        tx.Commit();
    }

    public static BankAccount? AuthenticateByPinOnly(string pin)
    {
        using var conn = OpenConnection();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT AccountNumber, CardNumber, FullName, Balance, IsDefaultPin
            FROM Accounts WHERE PinHash = $p;
        ";
        cmd.Parameters.AddWithValue("$p", HashPin(pin.Trim()));

        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;

        var account = MapAccount(reader);
        reader.Close();

        InsertTransaction(conn, null, account.AccountNumber, "SUCCESSFUL PIN LOGIN", 0m, account.Balance);
        return account;
    }

    public static BankAccount? GetAccount(string accountNumber)
    {
        if (string.IsNullOrWhiteSpace(accountNumber)) return null;

        using var conn = OpenConnection();
        return GetAccountInternal(conn, null, accountNumber.Trim());
    }

    public static OperationResult ChangePin(string accountNumber, string currentPin, string newPin)
    {
        currentPin = currentPin.Trim();
        newPin = newPin.Trim();

        using var conn = OpenConnection();
        var account = GetAccountInternal(conn, null, accountNumber);
        if (account == null)
        {
            return OperationResult.Fail("Account Not Found", "Unable to locate the active account.");
        }

        if (!VerifyAccountPin(conn, accountNumber, currentPin))
        {
            InsertTransaction(conn, null, accountNumber, "FAILED PIN CHANGE ATTEMPT", 0m, account.Balance);
            return OperationResult.Fail(
                "Incorrect Current PIN",
                "The current 4-digit PIN you entered is incorrect.");
        }

        if (newPin.Length != 4 || !newPin.All(char.IsDigit))
        {
            return OperationResult.Fail(
                "Invalid New PIN",
                "Your new PIN must be exactly 4 numeric digits (e.g., 5678).");
        }

        if (newPin == currentPin)
        {
            return OperationResult.Fail(
                "Same PIN Entered",
                "Your new PIN must be different from your current 4-digit PIN.");
        }

        if (IsPinTakenByOtherAccount(conn, newPin, accountNumber))
        {
            return OperationResult.Fail(
                "PIN Unavailable",
                "Please choose a different 4-digit PIN.");
        }

        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE Accounts SET PinHash = $p, IsDefaultPin = 0 WHERE AccountNumber = $a;";
        cmd.Parameters.AddWithValue("$p", HashPin(newPin));
        cmd.Parameters.AddWithValue("$a", accountNumber);
        cmd.ExecuteNonQuery();

        InsertTransaction(conn, tx, accountNumber, "PIN CHANGED SUCCESSFULLY", 0m, account.Balance);
        tx.Commit();

        return OperationResult.Ok(
            "PIN Updated Successfully",
            "Your 4-digit ATM PIN has been updated and secured with SHA-256 hashing.");
    }

    public static OperationResult Deposit(string accountNumber, decimal amount)
    {
        if (amount <= 0)
        {
            return OperationResult.Fail(
                "Invalid Deposit Amount",
                "Please enter a deposit amount greater than KES 0.00.");
        }

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        var acc = GetAccountInternal(conn, tx, accountNumber);
        if (acc == null)
        {
            return OperationResult.Fail("Account Not Found", "Unable to locate your account.");
        }

        decimal newBalance = acc.Balance + amount;
        UpdateBalance(conn, tx, accountNumber, newBalance);
        string refCode = InsertTransaction(conn, tx, accountNumber, "CASH DEPOSIT", amount, newBalance);
        tx.Commit();

        acc.Balance = newBalance;
        var receipt = ReceiptService.GenerateTransactionReceipt(
            acc,
            "CASH DEPOSIT",
            amount,
            refCode,
            "SELF CASH DEPOSIT",
            _receiptOutputDirectory);

        return OperationResult.Ok(
            "Cash Deposit Successful",
            $"KES {amount:N2} has been credited. New balance: KES {newBalance:N2}.",
            receipt);
    }

    public static OperationResult Withdraw(string accountNumber, decimal amount)
    {
        if (amount < 200)
        {
            return OperationResult.Fail(
                "Below Minimum Limit",
                "Minimum ATM cash withdrawal amount is KES 200.00.");
        }

        if (amount > 40000)
        {
            return OperationResult.Fail(
                "Exceeds Daily ATM Limit",
                "Maximum ATM cash withdrawal limit is KES 40,000.00 per transaction.");
        }

        if (amount % 100 != 0)
        {
            return OperationResult.Fail(
                "Invalid Denomination",
                "Withdrawals must be in multiples of KES 100 (e.g., 200, 500, 1,000, 5,000).");
        }

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        var acc = GetAccountInternal(conn, tx, accountNumber);
        if (acc == null)
        {
            return OperationResult.Fail("Account Not Found", "Unable to locate your account.");
        }

        if (acc.Balance < amount)
        {
            InsertTransaction(conn, tx, accountNumber, "DECLINED WITHDRAWAL (LOW FUNDS)", amount, acc.Balance);
            tx.Commit();
            return OperationResult.Fail(
                "Insufficient Funds",
                $"Available balance is KES {acc.Balance:N2}. Please enter a lower amount.");
        }

        decimal newBalance = acc.Balance - amount;
        UpdateBalance(conn, tx, accountNumber, newBalance);
        string refCode = InsertTransaction(conn, tx, accountNumber, "CASH WITHDRAWAL", amount, newBalance);
        tx.Commit();

        acc.Balance = newBalance;
        var receipt = ReceiptService.GenerateTransactionReceipt(
            acc,
            "ATM CASH WITHDRAWAL",
            amount,
            refCode,
            "CASH DISPENSED",
            _receiptOutputDirectory);

        return OperationResult.Ok(
            "Cash Dispensed Successfully",
            $"Please take your cash: KES {amount:N2}. Remaining balance: KES {newBalance:N2}.",
            receipt);
    }

    public static OperationResult TransferFunds(string senderAccountNo, string recipientAccountNo, decimal amount)
    {
        recipientAccountNo = recipientAccountNo.Trim();

        if (string.IsNullOrEmpty(recipientAccountNo))
        {
            return OperationResult.Fail(
                "Missing Recipient Account",
                "Please enter a valid 12-digit recipient Imara Bank account number.");
        }

        if (senderAccountNo == recipientAccountNo)
        {
            return OperationResult.Fail(
                "Invalid Recipient",
                "You cannot transfer funds to your own account.");
        }

        if (amount <= 0)
        {
            return OperationResult.Fail(
                "Invalid Transfer Amount",
                "Transfer amount must be greater than KES 0.00.");
        }

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        var sender = GetAccountInternal(conn, tx, senderAccountNo);
        var recipient = GetAccountInternal(conn, tx, recipientAccountNo);

        if (sender == null)
        {
            return OperationResult.Fail("Sender Error", "Unable to locate the active sender account.");
        }

        if (recipient == null)
        {
            return OperationResult.Fail(
                "Recipient Not Found",
                $"Recipient Account Number '{recipientAccountNo}' was not found at Imara Bank.");
        }

        if (sender.Balance < amount)
        {
            InsertTransaction(conn, tx, sender.AccountNumber, "DECLINED TRANSFER (LOW FUNDS)", amount, sender.Balance);
            tx.Commit();
            return OperationResult.Fail(
                "Insufficient Funds",
                $"Available balance is KES {sender.Balance:N2}.");
        }

        decimal senderNewBal = sender.Balance - amount;
        decimal recipientNewBal = recipient.Balance + amount;

        UpdateBalance(conn, tx, sender.AccountNumber, senderNewBal);
        UpdateBalance(conn, tx, recipient.AccountNumber, recipientNewBal);

        string refCode = InsertTransaction(
            conn,
            tx,
            sender.AccountNumber,
            $"TRANSFER TO {recipient.AccountNumber}",
            amount,
            senderNewBal);

        InsertTransaction(
            conn,
            tx,
            recipient.AccountNumber,
            $"TRANSFER FROM {sender.AccountNumber}",
            amount,
            recipientNewBal);

        tx.Commit();

        sender.Balance = senderNewBal;
        var receipt = ReceiptService.GenerateTransactionReceipt(
            sender,
            "INTERNAL FUNDS TRANSFER",
            amount,
            refCode,
            $"TO: {recipient.FullName} ({recipient.AccountNumber})",
            _receiptOutputDirectory);

        return OperationResult.Ok(
            "Funds Transfer Complete",
            $"Transferred KES {amount:N2} to {recipient.FullName}. Remaining balance: KES {senderNewBal:N2}.",
            receipt);
    }

    public static List<TransactionRecord> GetTransactions(
        string accountNumber,
        int limit = 50,
        string filter = "ALL")
    {
        var results = new List<TransactionRecord>();
        using var conn = OpenConnection();

        string filterClause = filter.ToUpperInvariant() switch
        {
            "FINANCIAL" => "AND Amount > 0 AND UPPER(Type) NOT LIKE '%DECLINED%'",
            "SECURITY" => "AND (Amount <= 0 OR UPPER(Type) LIKE '%DECLINED%')",
            _ => string.Empty
        };

        using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"
            SELECT Id, ReferenceCode, AccountNumber, Type, Amount, BalanceAfter, Timestamp
            FROM Transactions
            WHERE AccountNumber = $a {filterClause}
            ORDER BY Id DESC
            LIMIT $limit;
        ";
        cmd.Parameters.AddWithValue("$a", accountNumber.Trim());
        cmd.Parameters.AddWithValue("$limit", Math.Max(1, limit));

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            results.Add(new TransactionRecord
            {
                Id = reader.GetInt64(0),
                ReferenceCode = reader.GetString(1),
                AccountNumber = reader.GetString(2),
                Type = reader.GetString(3),
                Amount = Convert.ToDecimal(reader.GetDouble(4)),
                BalanceAfter = Convert.ToDecimal(reader.GetDouble(5)),
                Timestamp = reader.GetString(6)
            });
        }

        return results;
    }

    public static AccountStats GetAccountStats(string accountNumber)
    {
        var records = GetTransactions(accountNumber, 500, "ALL");
        decimal totalDeposits = 0m;
        decimal totalOutflows = 0m;

        foreach (var tx in records)
        {
            if (tx.IsCredit) totalDeposits += tx.Amount;
            else if (tx.IsDebit) totalOutflows += tx.Amount;
        }

        return new AccountStats
        {
            TotalDeposits = totalDeposits,
            TotalOutflows = totalOutflows,
            TransactionCount = records.Count
        };
    }

    public static ReceiptData CreateBalanceInquiryReceipt(BankAccount acc)
    {
        using var conn = OpenConnection();
        string refCode = InsertTransaction(conn, null, acc.AccountNumber, "BALANCE INQUIRY", 0m, acc.Balance, "INQ");
        return ReceiptService.GenerateTransactionReceipt(
            acc,
            "BALANCE INQUIRY",
            0m,
            refCode,
            "ACCOUNT STATUS: ACTIVE",
            _receiptOutputDirectory);
    }

    public static ReceiptData CreateMiniStatementReceipt(BankAccount acc)
    {
        using var conn = OpenConnection();
        string refCode = InsertTransaction(conn, null, acc.AccountNumber, "MINI STATEMENT PRINTED", 0m, acc.Balance, "STM");
        var recent = GetTransactions(acc.AccountNumber, 10, "ALL");
        return ReceiptService.GenerateMiniStatementReceipt(
            acc,
            recent,
            refCode,
            _receiptOutputDirectory);
    }

    public static void LogSecurityEvent(string eventType, string accountOrTerminal = "TERMINAL-AUTH")
    {
        using var conn = OpenConnection();
        InsertTransaction(conn, null, accountOrTerminal, eventType, 0m, 0m);
    }

    public static string GetSetting(string key, string defaultValue = "")
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Value FROM AppSettings WHERE Key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        var result = cmd.ExecuteScalar();
        return result is string value ? value : defaultValue;
    }

    public static void SetSetting(string key, string value)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO AppSettings (Key, Value)
            VALUES ($k, $v)
            ON CONFLICT(Key) DO UPDATE SET Value = $v;
        ";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    private static bool VerifyAccountPin(SqliteConnection conn, string accountNumber, string pin)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Accounts WHERE AccountNumber = $a AND PinHash = $p;";
        cmd.Parameters.AddWithValue("$a", accountNumber);
        cmd.Parameters.AddWithValue("$p", HashPin(pin));
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0) > 0;
    }

    private static bool IsPinTakenByOtherAccount(SqliteConnection conn, string pin, string currentAccountNumber)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Accounts WHERE PinHash = $p AND AccountNumber <> $a;";
        cmd.Parameters.AddWithValue("$p", HashPin(pin));
        cmd.Parameters.AddWithValue("$a", currentAccountNumber);
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0) > 0;
    }

    private static BankAccount? GetAccountInternal(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string accountNumber)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"
            SELECT AccountNumber, CardNumber, FullName, Balance, IsDefaultPin
            FROM Accounts WHERE AccountNumber = $a;
        ";
        cmd.Parameters.AddWithValue("$a", accountNumber.Trim());

        using var reader = cmd.ExecuteReader();
        return reader.Read() ? MapAccount(reader) : null;
    }

    private static BankAccount MapAccount(SqliteDataReader reader) => new()
    {
        AccountNumber = reader.GetString(0),
        CardNumber = reader.GetString(1),
        FullName = reader.GetString(2),
        Balance = Convert.ToDecimal(reader.GetDouble(3)),
        IsDefaultPin = reader.GetInt32(4) == 1
    };

    private static void UpdateBalance(
        SqliteConnection conn,
        SqliteTransaction tx,
        string accountNumber,
        decimal newBalance)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE Accounts SET Balance = $b WHERE AccountNumber = $a;";
        cmd.Parameters.AddWithValue("$b", (double)newBalance);
        cmd.Parameters.AddWithValue("$a", accountNumber);
        cmd.ExecuteNonQuery();
    }

    private static string InsertTransaction(
        SqliteConnection conn,
        SqliteTransaction? tx,
        string accountNumber,
        string type,
        decimal amount,
        decimal balanceAfter,
        string refPrefix = "IBK")
    {
        string refCode = GenerateReferenceCode(refPrefix);

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"
            INSERT INTO Transactions (ReferenceCode, AccountNumber, Type, Amount, BalanceAfter, Timestamp)
            VALUES ($r, $a, $t, $amt, $b, $ts);
        ";
        cmd.Parameters.AddWithValue("$r", refCode);
        cmd.Parameters.AddWithValue("$a", accountNumber);
        cmd.Parameters.AddWithValue("$t", type);
        cmd.Parameters.AddWithValue("$amt", (double)amount);
        cmd.Parameters.AddWithValue("$b", (double)balanceAfter);
        cmd.Parameters.AddWithValue("$ts", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        cmd.ExecuteNonQuery();

        return refCode;
    }
}
