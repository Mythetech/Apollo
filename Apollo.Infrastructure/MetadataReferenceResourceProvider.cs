using Apollo.Infrastructure.Resources;
using Apollo.Infrastructure.Webcil;
using Microsoft.CodeAnalysis;

namespace Apollo.Infrastructure;

public class MetadataReferenceResourceProvider : IMetadataReferenceResolver
{
    private readonly string _baseUri;
    private readonly IResourceResolver _resourceResolver;

    public MetadataReferenceResourceProvider(string baseUri)
    {
        _baseUri = baseUri;
        _resourceResolver = new ResourceResolver(baseUri);
    }

    public async Task<PortableExecutableReference> GetMetadataReferenceAsync(string wasmModule)
    {
        var httpClient = new HttpClient();
        var resource = await _resourceResolver.ResolveResource(wasmModule);
        await using var stream = await httpClient.GetStreamAsync(FrameworkUri.For(_baseUri, resource));
        var peBytes = WebcilConverterUtil.ConvertFromWebcil(stream);

        using var peStream = new MemoryStream(peBytes);
        return MetadataReference.CreateFromStream(peStream);
    }
}
