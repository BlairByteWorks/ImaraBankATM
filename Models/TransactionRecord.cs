using System;

namespace ImaraBankATM.Models;

public class TransactionRecord
{
    public long Id { get; set; }
    public string ReferenceCode { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }
    public string Timestamp { get; set; } = string.Empty;

    public bool IsDeclined =>
        Type.Contains("DECLINED", StringComparison.OrdinalIgnoreCase);

    public bool IsCredit =>
        !IsDeclined && (
            Type.Contains("DEPOSIT", StringComparison.OrdinalIgnoreCase) ||
            Type.Contains("OPENING BALANCE", StringComparison.OrdinalIgnoreCase) ||
            Type.StartsWith("TRANSFER FROM", StringComparison.OrdinalIgnoreCase));

    public bool IsDebit =>
        !IsDeclined && (
            Type.Contains("WITHDRAWAL", StringComparison.OrdinalIgnoreCase) ||
            Type.StartsWith("TRANSFER TO", StringComparison.OrdinalIgnoreCase));

    public bool IsFinancial => Amount > 0 && !IsDeclined;

    public bool IsSecurityEvent => !IsFinancial;

    public string SignedAmountDisplay
    {
        get
        {
            if (Amount <= 0) return "—";
            if (IsCredit) return $"+KES {Amount:N2}";
            if (IsDebit) return $"-KES {Amount:N2}";
            return $"KES {Amount:N2}";
        }
    }

    public string BalanceAfterDisplay =>
        BalanceAfter > 0 || IsFinancial ? $"KES {BalanceAfter:N2}" : "—";

    public string BadgeCategory
    {
        get
        {
            if (IsDeclined) return "DECLINED";
            if (IsCredit) return "CREDIT";
            if (IsDebit) return "DEBIT";
            return "SECURITY";
        }
    }
}
