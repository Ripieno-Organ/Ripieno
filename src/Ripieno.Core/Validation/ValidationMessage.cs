namespace Ripieno.Core.Validation;

public enum ValidationSeverity { Info, Warning, Error }

public record ValidationMessage(
    ValidationSeverity Severity,
    string Section,
    string Attribute,
    string Message
);

public class ValidationResult
{
    public List<ValidationMessage> Messages { get; } = new();
    public bool IsValid => !Messages.Any(m => m.Severity == ValidationSeverity.Error);
    public int ErrorCount => Messages.Count(m => m.Severity == ValidationSeverity.Error);
    public int WarningCount => Messages.Count(m => m.Severity == ValidationSeverity.Warning);

    public void AddError(string section, string attribute, string message) =>
        Messages.Add(new ValidationMessage(ValidationSeverity.Error, section, attribute, message));

    public void AddWarning(string section, string attribute, string message) =>
        Messages.Add(new ValidationMessage(ValidationSeverity.Warning, section, attribute, message));

    public void AddInfo(string section, string attribute, string message) =>
        Messages.Add(new ValidationMessage(ValidationSeverity.Info, section, attribute, message));
}
