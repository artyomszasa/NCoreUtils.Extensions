namespace NCoreUtils.HttpRetry;

public static class HttpRequestMessageFactory
{
    /// <summary>
    /// Content types that can be serialized multiple times. Only exact type matches are considered as derived types
    /// may override serialization.
    /// </summary>
    private static bool IsReusableContent(HttpContent content)
    {
        var type = content.GetType();
        return type == typeof(ByteArrayContent)
            || type == typeof(StringContent)
            || type == typeof(FormUrlEncodedContent)
            || type == typeof(ReadOnlyMemoryContent);
    }

    public static IHttpRequestMessageFactory CreateRequestMessageFactory(HttpRequestMessage source)
    {
        // NOTE: content-less requests can be safely re-created.
        if (source.Content is null)
        {
            return new ReusableContentRequestMessageFactory(source);
        }
        // NOTE: in-memory content types can be serialized multiple times.
        if (IsReusableContent(source.Content))
        {
            return new ReusableContentRequestMessageFactory(source);
        }
        // NOTE: any other content (including zero-length content, e.g. StreamContent over a non-seekable empty
        // stream) is not guaranteed to be serializable more than once and thus must be buffered. Buffering empty
        // content is cheap: no inline buffer or temporary file is allocated.
        return new CloningRequestMessageFactory(source);
    }
}
