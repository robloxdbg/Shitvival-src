using Rbx.Api.Site;
namespace Rbx.Api.Tests;

public class ChatFilterTests
{
    [Theory]
    [InlineData("hello there", "hello there")]
    [InlineData("what a classic assassin", "what a classic assassin")]
    [InlineData("you fuuuck", "you ######")]
    [InlineData("call me 555 123 4567", "call me ############")]
    public void Masks_only_what_it_should(string input, string expected) => Assert.Equal(expected, ChatFilter.Apply(input));

    [Fact] public void Catches_leetspeak_and_email() { Assert.DoesNotContain("sh", ChatFilter.Apply("sh1t").Replace("#", "")); Assert.DoesNotContain("@", ChatFilter.Apply("me@x.com")); }
}
