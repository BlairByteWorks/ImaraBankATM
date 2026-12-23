using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ImaraBankATM.Models;

namespace ImaraBankATM.Services;

public static class ReceiptService
{
    public const string TerminalId = "IBK-ATM-NRB-001 (KENYATTA AVE)";

    public static string ReceiptsDirectory =>
        Path.Combine(AppContext.BaseDirectory, "Receipts");

    public static ReceiptData GenerateTransactionReceipt(
        BankAccount acc,
        string transType,
        decimal amount,
        string refCode,
        string extraDetails,
        string? outputDirectory = null)
    {
        string folder = string.IsNullOrWhiteSpace(outputDirectory) ? ReceiptsDirectory : outputDirectory;
        Directory.CreateDirectory(folder);

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        string maskedCard = acc.MaskedCardNumber;

        var sb = new StringBuilder();
        sb.AppendLine("================================================");
        sb.AppendLine("            IMARA BANK KENYA LIMITED            ");
        sb.AppendLine("        Karibu Imara Bank. Pamoja Tunajenga.    ");
        sb.AppendLine("================================================");
        sb.AppendLine($"TERMINAL ID    : {TerminalId}");
        sb.AppendLine($"DATE & TIME    : {timestamp}");
        sb.AppendLine($"REFERENCE NO   : {refCode}");
        sb.AppendLine("------------------------------------------------");
        sb.AppendLine($"CUSTOMER NAME  : {acc.FullName}");
        sb.AppendLine($"ACCOUNT NUMBER : {acc.AccountNumber}");
        sb.AppendLine($"ATM CARD NO    : {maskedCard}");
        sb.AppendLine("------------------------------------------------");
        sb.AppendLine($"TRANSACTION    : {transType}");
        if (amount > 0)
        {
            sb.AppendLine($"TRAN AMOUNT    : KES {amount:N2}");
        }
        sb.AppendLine($"DETAILS        : {extraDetails}");
        sb.AppendLine("------------------------------------------------");
        sb.AppendLine($"LEDGER BALANCE : KES {acc.Balance:N2}");
        sb.AppendLine($"AVAIL BALANCE  : KES {acc.Balance:N2}");
        sb.AppendLine("================================================");
        sb.AppendLine("  THANK YOU FOR BANKING WITH IMARA BANK KENYA   ");
        sb.AppendLine("    Customer Care: 0800 721 000 | imarabank.ke  ");
        sb.AppendLine("================================================");

        string baseName = $"IBK_Receipt_{acc.AccountNumber}_{DateTime.Now:yyyyMMdd_HHmmss}";
        string savedFilePath = ResolveUniquePath(folder, baseName, refCode);
        string formattedText = sb.ToString();
        File.WriteAllText(savedFilePath, formattedText);

        return new ReceiptData
        {
            ReferenceCode = refCode,
            Timestamp = timestamp,
            TerminalId = TerminalId,
            CustomerName = acc.FullName,
            AccountNumber = acc.AccountNumber,
            MaskedCardNumber = maskedCard,
            TransactionType = transType,
            Amount = amount,
            Details = extraDetails,
            LedgerBalance = acc.Balance,
            AvailableBalance = acc.Balance,
            FormattedText = formattedText,
            SavedFilePath = savedFilePath
        };
    }

    public static ReceiptData GenerateMiniStatementReceipt(
        BankAccount acc,
        IReadOnlyList<TransactionRecord> transactions,
        string refCode,
        string? outputDirectory = null)
    {
        string folder = string.IsNullOrWhiteSpace(outputDirectory) ? ReceiptsDirectory : outputDirectory;
        Directory.CreateDirectory(folder);

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        string maskedCard = acc.MaskedCardNumber;

        var sb = new StringBuilder();
        sb.AppendLine("================================================");
        sb.AppendLine("            IMARA BANK KENYA LIMITED            ");
        sb.AppendLine("               OFFICIAL MINI-STATEMENT          ");
        sb.AppendLine("================================================");
        sb.AppendLine($"TERMINAL ID    : {TerminalId}");
        sb.AppendLine($"DATE & TIME    : {timestamp}");
        sb.AppendLine($"REFERENCE NO   : {refCode}");
        sb.AppendLine("------------------------------------------------");
        sb.AppendLine($"CUSTOMER NAME  : {acc.FullName}");
        sb.AppendLine($"ACCOUNT NUMBER : {acc.AccountNumber}");
        sb.AppendLine($"ATM CARD NO    : {maskedCard}");
        sb.AppendLine("------------------------------------------------");
        sb.AppendLine("DATE       DESCRIPTION            AMOUNT (KES)  ");
        sb.AppendLine("------------------------------------------------");

        int count = 0;
        foreach (var tx in transactions)
        {
            if (count >= 10) break;
            string shortDate = tx.Timestamp.Length >= 10 ? tx.Timestamp[5..10] : tx.Timestamp;
            string shortTime = tx.Timestamp.Length >= 16 ? tx.Timestamp[11..16] : "";
            string desc = tx.Type.Length > 21 ? tx.Type[..21] : tx.Type;
            string amtCol = tx.Amount > 0
                ? (tx.IsCredit ? $"+{tx.Amount:N0}" : tx.IsDebit ? $"-{tx.Amount:N0}" : $"{tx.Amount:N0}")
                : "INFO";
            sb.AppendLine($"{shortDate} {shortTime,-4} {desc,-21} {amtCol,13}");
            count++;
        }

        if (count == 0)
        {
            sb.AppendLine("No transactions recorded for this account yet.  ");
        }

        sb.AppendLine("------------------------------------------------");
        sb.AppendLine($"LEDGER BALANCE : KES {acc.Balance:N2}");
        sb.AppendLine($"AVAIL BALANCE  : KES {acc.Balance:N2}");
        sb.AppendLine("================================================");
        sb.AppendLine("  THANK YOU FOR BANKING WITH IMARA BANK KENYA   ");
        sb.AppendLine("    Customer Care: 0800 721 000 | imarabank.ke  ");
        sb.AppendLine("================================================");

        string baseName = $"IBK_MiniStatement_{acc.AccountNumber}_{DateTime.Now:yyyyMMdd_HHmmss}";
        string savedFilePath = ResolveUniquePath(folder, baseName, refCode);
        string formattedText = sb.ToString();
        File.WriteAllText(savedFilePath, formattedText);

        return new ReceiptData
        {
            ReferenceCode = refCode,
            Timestamp = timestamp,
            TerminalId = TerminalId,
            CustomerName = acc.FullName,
            AccountNumber = acc.AccountNumber,
            MaskedCardNumber = maskedCard,
            TransactionType = "OFFICIAL MINI-STATEMENT",
            Amount = 0m,
            Details = $"LAST {count} RECORDED ACTIVITIES",
            LedgerBalance = acc.Balance,
            AvailableBalance = acc.Balance,
            FormattedText = formattedText,
            SavedFilePath = savedFilePath
        };
    }

    private static string ResolveUniquePath(string folder, string baseName, string refCode)
    {
        string candidate = Path.Combine(folder, $"{baseName}.txt");
        if (!File.Exists(candidate)) return candidate;
        return Path.Combine(folder, $"{baseName}_{refCode}.txt");
    }
}
