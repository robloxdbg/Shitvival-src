using System.Text.Json;

namespace Rbx.Api.Site;

// Shared by native-client settings and the RCC's verified join response.
// Consent is never inferred from age or from the presence of a join ticket.
public static class VoicePermissions
{
    public static bool OptedIn(string? settings)
    {
        if (string.IsNullOrWhiteSpace(settings)) return false;
        try
        {
            using var doc = JsonDocument.Parse(settings);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("voiceChatOptIn", out var consent)
                && consent.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return false; }
    }

    public static bool Enabled(bool isUnder13, string? settings, bool nativeEnabled)
        => nativeEnabled && !isUnder13 && OptedIn(settings);
}
