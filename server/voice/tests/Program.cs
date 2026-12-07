using Rbx.Api.Site;

var cases = new (bool under13, string? settings, bool ready, bool expected)[]
{
    (false, null, true, false),
    (false, "{}", true, false),
    (false, "{\"voiceChatOptIn\":true}", true, true),
    (false, "{\"voiceChatOptIn\":true}", false, false),
    (true, "{\"voiceChatOptIn\":true}", true, false),
    (false, "{\"voiceChatOptIn\":false}", true, false),
    (false, "{\"voiceChatOptIn\":\"true\"}", true, false),
    (false, "[true]", true, false),
    (false, "{invalid", true, false),
};
foreach (var item in cases)
    if (VoicePermissions.Enabled(item.under13, item.settings, item.ready) != item.expected)
        throw new Exception("Voice consent, age restriction, or readiness check failed.");
Console.WriteLine("PASS: consent, age restriction, readiness, and malformed settings (9 cases)");
