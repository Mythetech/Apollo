using Apollo.Infrastructure.Resources;
using Shouldly;
using Xunit;

namespace Apollo.Test.Infrastructure;

public class FrameworkUriTests
{
    [Theory(DisplayName = "Framework files resolve under the app's _framework folder")]
    [InlineData("https://mythetech.github.io/Apollo/", "dotnet.js", "https://mythetech.github.io/Apollo/_framework/dotnet.js")]
    [InlineData("https://mythetech.github.io/Apollo", "dotnet.js", "https://mythetech.github.io/Apollo/_framework/dotnet.js")]
    [InlineData("https://localhost:7092/", "System.Runtime.abc123.wasm", "https://localhost:7092/_framework/System.Runtime.abc123.wasm")]
    public void For_JoinsUnderTheFrameworkFolder(string baseUri, string fileName, string expected)
    {
        FrameworkUri.For(baseUri, fileName).ToString().ShouldBe(expected);
    }
}
