using System;

namespace ImaraBankATM.Models;

public class BankAccount
{
    public string AccountNumber { get; set; } = string.Empty;
    public string CardNumber { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public decimal Balance { get; set; }
    public bool IsDefaultPin { get; set; }

    public string MaskedCardNumber =>
        CardNumber.Length >= 4
            ? "XXXX-XXXX-XXXX-" + CardNumber[^4..]
            : CardNumber;

    public string SpacedMaskedCard =>
        CardNumber.Length >= 4
            ? "••••  ••••  ••••  " + CardNumber[^4..]
            : CardNumber;

    public string Initials
    {
        get
        {
            if (string.IsNullOrWhiteSpace(FullName)) return "IB";
            var parts = FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1) return parts[0][0].ToString().ToUpperInvariant();
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
        }
    }
}
