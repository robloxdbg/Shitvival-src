namespace Rbx.Api.Site;

/// <summary>
/// Ryzon's trimmed site chrome, applied to captured bundles as they are served so it no longer
/// depends on running tools/patch-chrome.ps1 against the page cache. Every replacement is a
/// literal string taken from the capture (a regex once broke the Navigation bundle).
/// </summary>
public static class ChromeTrim
{
    const string NavBlock = "blog:{url:(0,az.getAbsoluteUrl)(\"https://blog.roblox.com\"),idSelector:\"nav-blog\",iconClass:\"icon-nav-blog\",name:\"newsroom\",labelTranslationKey:\"Label.Newsroom\",blankTarget:!0},shop:{isModal:!0,idSelector:\"nav-shop\",iconClass:\"icon-nav-shop\",name:\"shop\",labelTranslationKey:\"Label.OfficialStore\"},giftcards:{url:(0,az.getAbsoluteUrl)(\"/giftcards-us\"),idSelector:\"nav-giftcards\",iconClass:\"icon-nav-giftcards\",name:\"giftcards\",labelTranslationKey:\"Label.GiftCards\"}";

    static readonly string[] NavNodes =
    {
        "(0,tS.jsx)(C6,{path:new URL(\"https://blog.roblox.com\"),isCurrentPath:!1,icon:\"icon-regular-fountain-pen-nib\",text:f(\"Label.Newsroom\")}),",
        "(0,tS.jsx)(C7,{}),",
        "(0,tS.jsx)(C6,{path:\"/giftcards-us\",isCurrentPath:/^\\/([a-z]{2}\\/)?giftcards-us(\\/|$)/.test(c),icon:\"icon-regular-gift-card\",text:f(\"Label.GiftCards\")}),",
    };

    static readonly string[] MenuItems =
    {
        "quickLogin:{url:(0,az.getAbsoluteUrl)(\"/home\"),label:\"Label.sQuickLogin\",namespace:\"Common.AlertsAndOptions\"},",
        "safetySupport:{url:(0,az.getAbsoluteUrl)(\"/help-safety\"),label:\"Label.HelpAndSafety\",namespace:\"CommonUI.Features\"},",
    };

    static readonly System.Text.RegularExpressions.Regex FooterList = new(
        "(?s)([QJ])=\\[\\{name:\"about\".*?\\{name:\"sitemap\"[^\\]]*\\]", System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly System.Text.RegularExpressions.Regex Privacy = new(
        "\\{name:\"your-privacy-choices\".*?\\}", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.Singleline);

    const string FooterExtras = "{name:\"discord\",path:\"https://discord.gg/M2nr4J5VtQ\",label:\"Discord\",external:!0},{name:\"redeem\",path:\"/redeem\",label:\"Redeem\",target:\"_self\"},";


    // Settings > Security > Two-step verification: the card's "Email" method sends its codes to the account's linked Discord instead.
    // The card gates on a verified email from /my/settings/json; a linked Discord (IsDiscordLinked, added by Pages2026ApiController) passes.
    static readonly (string From, string To)[] TwoStep =
    {
        ("return null!==r&&r.IsEmailOnFile&&r.IsEmailVerified}", "return null!==r&&(!!r.IsDiscordLinked||r.IsEmailOnFile&&r.IsEmailVerified)}"),
        ("\"Label.EmailTwoStepVerificationCodes\":\"Email (Secure)\"", "\"Label.EmailTwoStepVerificationCodes\":\"Discord (Secure)\""),
        ("\"Heading.Email\":\"Email (Secure)\"", "\"Heading.Email\":\"Discord (Secure)\""),
        ("\"Label.TwoStepVerificationEmail\":\"Receive unique security codes at your specified email.\"", "\"Label.TwoStepVerificationEmail\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Label.TwoStepPrerequisite\":\"Receive unique security codes at your specified email.\"", "\"Label.TwoStepPrerequisite\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Description.TwoStepVerificationSecondary\":\"Receive unique security codes at your specified email.\"", "\"Description.TwoStepVerificationSecondary\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Description.TwoStepverificationSecondaryEnabled\":\"Receive unique security codes at {email}.\"", "\"Description.TwoStepverificationSecondaryEnabled\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Label.EmailTwoStepVerificationCodesToggledOn\":\"Your Account is Protected via Email Verification\"", "\"Label.EmailTwoStepVerificationCodesToggledOn\":\"Your Account is Protected via Discord Verification\""),
        ("\"Label.Dialog.EmailRequired\":\"Email Required\"", "\"Label.Dialog.EmailRequired\":\"Discord Required\""),
        ("\"Description.Dialog.MissingEmailTwoStepVerification\":\"You must provide and verify your email before you can enable 2 Step Verification.\"", "\"Description.Dialog.MissingEmailTwoStepVerification\":\"You must link your Discord account (Settings > Connections) before you can enable 2 Step Verification.\""),
        ("\"Description.Dialog.UnverifiedEmailTwoStepVerification\":\"You must verify your email before you can enable 2 Step Verification.\"", "\"Description.Dialog.UnverifiedEmailTwoStepVerification\":\"You must link your Discord account (Settings > Connections) before you can enable 2 Step Verification.\""),
    };

    const string FooterCss = "\n.container-footer ul{justify-content:center !important;}\n";

    public static string Apply(string text, string contentType)
    {
        if (text.Length < 200) return text;
        if (contentType.StartsWith("text/css", StringComparison.OrdinalIgnoreCase))
            return text.Contains("container-footer") && !text.Contains(".container-footer ul{justify-content:center") ? text + FooterCss : text;

        // footer: keep only "Your Privacy Choices"
        if (text.Contains("{name:\"your-privacy-choices\""))
            text = FooterList.Replace(text, m =>
            {
                var p = Privacy.Match(m.Value);
                return p.Success ? m.Groups[1].Value + "=[" + FooterExtras + p.Value + "]" : m.Value;
            });
        // already-trimmed bundles (only the privacy entry left): add the extras directly
        if (!text.Contains("{name:\"discord\"") && text.Contains("labelTranslationKey:\"Label.YourPrivacyChoices\""))
            text = System.Text.RegularExpressions.Regex.Replace(text, "([QJ])=\\[(\\{name:\"your-privacy-choices\")", m => m.Groups[1].Value + "=[" + FooterExtras + m.Groups[2].Value);
        // the extra links carry their own label and target (no translation key exists for them)
        if (text.Contains("{name:\"discord\""))
            text = text.Replace("children:[r(e.labelTranslationKey),e.postfixIcon?", "children:[e.label||r(e.labelTranslationKey),e.postfixIcon?")
                .Replace("href:ea.urlService.getUrlWithLocale(e.path,n.getRobloxLocale())", "href:e.external?e.path:ea.urlService.getUrlWithLocale(e.path,n.getRobloxLocale())")
                .Replace("target:\"_blank\",rel:\"noreferrer\",onClick:function(t){var r;return r=e.name", "target:e.target||\"_blank\",rel:\"noreferrer\",onClick:function(t){var r;return r=e.name");
        // left nav: Newsroom / Official Store / Gift Cards
        if (text.Contains("Label.OfficialStore")) text = text.Replace(NavBlock, "");
        if (text.Contains("Label.Newsroom") || text.Contains("Label.GiftCards"))
            foreach (var n in NavNodes) text = text.Replace(n, "");
        // account menu: Quick Sign In, Help & Safety
        if (text.Contains("Label.sQuickLogin") && text.Contains("settingsUrl:"))
            foreach (var i in MenuItems) text = text.Replace(i, "");
        // privacy panel copy
        if (text.Contains("\"Title.NoGpcDetected\""))
        {
            text = text.Replace("\"Title.NoGpcDetected\":\"No opt out signal currently detected\"", "\"Title.NoGpcDetected\":\"Ryzon doesn't use your data\"");
            text = text.Replace("\"Body.GpcMissingSettingIneligible\":\"You can use the Global Privacy Control (GPC) to opt-out of the sale and sharing of your personal information from your browser. No GPC signal is currently detected.{lineBreak}{lineBreak}{aTagStart}Learn more{aTagEnd} about Ryzon ads preferences.\"",
                "\"Body.GpcMissingSettingIneligible\":\"We don't sell or share your personal information and we don't use it for advertising, so there is nothing to opt out of.{lineBreak}{lineBreak}No action is needed.\"");
        }
        foreach (var (from, to) in TwoStep) if (text.Contains(from)) text = text.Replace(from, to);
        return text;
    }
}
