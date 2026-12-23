namespace ImaraBankATM.Models;

public class ReceiptData
{
    public string ReferenceCode { get; set; } = string.Empty;
    public string Timestamp { get; set; } = string.Empty;
    public string TerminalId { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string MaskedCardNumber { get; set; } = string.Empty;
    public string TransactionType { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Details { get; set; } = string.Empty;
    public decimal LedgerBalance { get; set; }
    public decimal AvailableBalance { get; set; }
    public string FormattedText { get; set; } = string.Empty;
    public string SavedFilePath { get; set; } = string.Empty;
}
