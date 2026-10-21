namespace BookFlow.Api.Logging;

public class RedactedException : Exception
{
    private readonly string _stackTrace;
    private readonly string _originalTypeName;

    public RedactedException(Exception original)
        : base(
            SensitiveDataRedactor.Redact(original.Message),
            original.InnerException != null ? new RedactedException(original.InnerException) : null)
    {
        _originalTypeName = original.GetType().FullName ?? original.GetType().Name;
        _stackTrace = SensitiveDataRedactor.Redact(original.StackTrace ?? string.Empty);
        HelpLink = original.HelpLink;
        Source = original.Source;
        HResult = original.HResult;
    }

    public override string StackTrace => _stackTrace;

    public override string ToString()
    {
        var result = $"{_originalTypeName}: {Message}";
        if (!string.IsNullOrEmpty(_stackTrace))
        {
            result += Environment.NewLine + _stackTrace;
        }

        if (InnerException != null)
        {
            result += " ---> " + InnerException.ToString() + Environment.NewLine + "   --- End of inner exception stack trace ---";
        }

        return result;
    }
}
