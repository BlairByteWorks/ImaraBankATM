namespace ImaraBankATM.Models;

public class OperationResult
{
    public bool Success { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public ReceiptData? Receipt { get; set; }

    public static OperationResult Ok(string title, string message, ReceiptData? receipt = null) =>
        new() { Success = true, Title = title, Message = message, Receipt = receipt };

    public static OperationResult Fail(string title, string message) =>
        new() { Success = false, Title = title, Message = message };
}
