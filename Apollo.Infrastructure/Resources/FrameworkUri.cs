namespace Apollo.Infrastructure.Resources;

public static class FrameworkUri
{
    public static Uri For(string baseUri, string fileName)
    {
        var root = baseUri.EndsWith('/') ? baseUri : baseUri + "/";
        return new Uri(new Uri(root), $"_framework/{fileName}");
    }
}
