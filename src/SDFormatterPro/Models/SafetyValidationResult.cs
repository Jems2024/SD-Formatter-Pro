namespace SDFormatterPro.Models;

public class SafetyValidationResult
{
    public bool IsSafe { get; set; }
    public DeviceSafetyStatus SafetyStatus { get; set; }
    public string UserMessage { get; set; } = string.Empty;
    public string TechnicalReason { get; set; } = string.Empty;

    public static SafetyValidationResult Safe(string message = "Lista para formatear") =>
        new()
        {
            IsSafe = true,
            SafetyStatus = DeviceSafetyStatus.SafeRemovable,
            UserMessage = message,
            TechnicalReason = "Verified as removable SD/flash storage."
        };

    public static SafetyValidationResult Unsafe(DeviceSafetyStatus status, string userMessage, string techReason) =>
        new()
        {
            IsSafe = false,
            SafetyStatus = status,
            UserMessage = userMessage,
            TechnicalReason = techReason
        };
}
