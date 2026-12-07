using System.Net;
using Rbx.Api.Site;
namespace Rbx.Api.Tests;
[Collection("db")]
public class AuthPageResourceTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Homepage_modal_dependencies_are_packaged_in_the_binary()
    {
        using var stream=typeof(Live2026Controller).Assembly.GetManifestResourceStream("Rbx.Api.Site.AffiliationDependencies");
        Assert.NotNull(stream);
        Assert.Contains("ReactStyleGuide",await new StreamReader(stream!).ReadToEndAsync());
        var page=await App.NewClient().Get("/");
        Assert.Equal(HttpStatusCode.OK,page.StatusCode);
        Assert.Contains("ReactStyleGuide",await page.Content.ReadAsStringAsync());
    }
}
