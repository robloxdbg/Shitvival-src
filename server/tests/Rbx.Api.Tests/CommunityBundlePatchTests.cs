using System.Net;
namespace Rbx.Api.Tests;
[Collection("db")]
public class CommunityBundlePatchTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Captured_community_chunk_is_explicitly_served_and_preserves_member_grammar()
    {
        var response=await App.NewClient().Get("/brand/GroupDetails.ryzon.js");
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.Equal("application/javascript",response.Content.Headers.ContentType?.MediaType);
        var js=await response.Content.ReadAsStringAsync();
        Assert.Contains("a=(0,(0,l.useTranslation)().translate)(nd.members[o][i])",js);
        Assert.Contains("o=1===n?\"singular\":\"plural\"",js);
        Assert.DoesNotContain("t?nd.members[o][i]:nd.followers[o][i]",js);
    }
}
