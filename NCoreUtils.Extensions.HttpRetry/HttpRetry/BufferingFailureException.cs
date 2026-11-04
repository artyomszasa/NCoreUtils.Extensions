namespace NCoreUtils.HttpRetry;

public class BufferingFailureException : Exception
{
    public BufferingFailureException(string message) : base(message) { }

    public BufferingFailureException(string message, Exception? innerException) : base(message, innerException) { }
}
