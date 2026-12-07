# Applies the Ryzon chrome trims to the served page cache and captures.
# Re-run after new captures or a fresh pages/cache: every step is idempotent.
param([string]$Root = 'C:\Users\Administrator\ryzon', [switch]$Bust, [switch]$Check)

$ErrorActionPreference = 'Stop'
$cache = Join-Path $Root 'pages\cache'
$manifest = Join-Path $Root 'reference\captures\2026-live\manifest.json'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$changed = 0

function Save-File([string]$path, [string]$text, [string]$old) {
    if ($text -eq $old) { return $false }
    if (Test-Path $path) { Copy-Item $path "$path.bak-$stamp" -Force }
    [IO.File]::WriteAllText($path, $text)
    return $true
}

# 1. Page titles: "Top Roblox Games" -> "Top Ryzon Games"
if (Test-Path $manifest) {
    $m = [IO.File]::ReadAllText($manifest)
    $m2 = [regex]::Replace($m, '("title":\s*"[^"]*?)Roblox', '$1Ryzon')
    if (Save-File $manifest $m2 $m) {
        $n = ([regex]::Matches($m, '"title":\s*"[^"]*Roblox')).Count
        Write-Host "titles rebranded: $n"
        $changed++
    }
}

# 2. Footer: keep only "Your Privacy Choices"
$footerRe = [regex]'(?s)([QJ])=\[\{name:"about".*?\{name:"sitemap"[^\]]*\]'
foreach ($hit in Get-ChildItem $cache -File -Filter '*.bin' | Select-String -Pattern '{name:"your-privacy-choices"' -SimpleMatch -List) {
    $text = [IO.File]::ReadAllText($hit.Path)
    $patched = $footerRe.Replace($text, [System.Text.RegularExpressions.MatchEvaluator] {
        param($m)
        $privacy = [regex]::Match($m.Value, '\{name:"your-privacy-choices".*?\}')
        if (-not $privacy.Success) { return $m.Value }
        $m.Groups[1].Value + '=[' + $privacy.Value + ']'
    })
    if (Save-File $hit.Path $patched $text) {
        Write-Host "footer trimmed: $($hit.Filename)"
        $changed++
    }
}

# 3. Left nav config: drop the Newsroom / Official Store / Buy Gift Cards entries
$navBlock = 'blog:{url:(0,az.getAbsoluteUrl)("https://blog.roblox.com"),idSelector:"nav-blog",iconClass:"icon-nav-blog",name:"newsroom",labelTranslationKey:"Label.Newsroom",blankTarget:!0},shop:{isModal:!0,idSelector:"nav-shop",iconClass:"icon-nav-shop",name:"shop",labelTranslationKey:"Label.OfficialStore"},giftcards:{url:(0,az.getAbsoluteUrl)("/giftcards-us"),idSelector:"nav-giftcards",iconClass:"icon-nav-giftcards",name:"giftcards",labelTranslationKey:"Label.GiftCards"}'
foreach ($hit in Get-ChildItem $cache -File -Filter '*.bin' | Select-String -Pattern 'labelTranslationKey:"Label.OfficialStore"' -SimpleMatch -List) {
    $text = [IO.File]::ReadAllText($hit.Path)
    if (-not $text.Contains($navBlock)) { continue }
    if (Save-File $hit.Path $text.Replace($navBlock, '') $text) {
        Write-Host "nav config trimmed: $($hit.Filename)"
        $changed++
    }
}

# 4. Left nav items rendered directly in the Navigation bundle.
# These are exact strings from the capture: a regex here is what silently broke the
# bundle once, so keep them literal and run -Check afterwards.
$navNodes = @(
    '(0,tS.jsx)(C6,{path:new URL("https://blog.roblox.com"),isCurrentPath:!1,icon:"icon-regular-fountain-pen-nib",text:f("Label.Newsroom")}),',
    '(0,tS.jsx)(C7,{}),',
    '(0,tS.jsx)(C6,{path:"/giftcards-us",isCurrentPath:/^\/([a-z]{2}\/)?giftcards-us(\/|$)/.test(c),icon:"icon-regular-gift-card",text:f("Label.GiftCards")}),'
)
foreach ($bin in Get-ChildItem $cache -File -Filter '*.bin') {
    $text = [IO.File]::ReadAllText($bin.FullName)
    if (-not ($text.Contains('Label.Newsroom') -or $text.Contains('Label.GiftCards'))) { continue }
    $n = $text
    foreach ($node in $navNodes) { $n = $n.Replace($node, '') }
    if (Save-File $bin.FullName $n $text) {
        Write-Host "nav items removed: $($bin.Name)"
        $changed++
    }
}

# 5. Sidebar event card: random looped clip (no audio) sized like the Great Build card.
# The original component body stays after the inserted return, so it is unreachable but
# still parsed - never close the function here, the capture's own brace does that.
$eventAnchor = 'Mt=function(){var e=(void 0===tv&&(tv=Cz()),tv);'
$eventCard = 'Mt=function(){var R=["/cdn/js/event-a.mp4","/cdn/js/event-b.mp4","/cdn/js/event-c.mp4"][Math.floor(3*Math.random())];return(0,tS.jsx)("li",{children:(0,tS.jsx)("a",{href:"/communities/1/Ryzon",className:"flex",children:(0,tS.jsx)("video",{src:R,autoPlay:!0,loop:!0,muted:!0,playsInline:!0,style:{width:"100%",aspectRatio:"1 / 1",objectFit:"cover",borderRadius:"8px",display:"block"}})})});var e=(void 0===tv&&(tv=Cz()),tv);'
foreach ($hit in Get-ChildItem $cache -File -Filter '*.bin' | Select-String -Pattern 'alt:"The Great Build"' -SimpleMatch -List) {
    $text = [IO.File]::ReadAllText($hit.Path)
    if ($text.Contains('/cdn/js/event-a.mp4')) { continue }
    if (-not $text.Contains($eventAnchor)) { Write-Host "event card anchor missing in $($hit.Filename)"; continue }
    if (Save-File $hit.Path $text.Replace($eventAnchor, $eventCard) $text) {
        Write-Host "event card installed: $($hit.Filename)"
        $changed++
    }
}

# 5c. Account menu: drop Quick Sign In and Help & Safety
$menuItems = @(
    'quickLogin:{url:(0,az.getAbsoluteUrl)("/home"),label:"Label.sQuickLogin",namespace:"Common.AlertsAndOptions"},',
    'safetySupport:{url:(0,az.getAbsoluteUrl)("/help-safety"),label:"Label.HelpAndSafety",namespace:"CommonUI.Features"},'
)
foreach ($bin in Get-ChildItem $cache -File -Filter '*.bin') {
    $text = [IO.File]::ReadAllText($bin.FullName)
    if (-not ($text.Contains('Label.sQuickLogin') -and $text.Contains('settingsUrl:'))) { continue }
    $n = $text
    foreach ($item in $menuItems) { $n = $n.Replace($item, '') }
    if (Save-File $bin.FullName $n $text) {
        Write-Host "account menu trimmed: $($bin.Name)"
        $changed++
    }
}

# 5b. Event clips are served from pages/archived-static/js via the /cdn/js fallback
$mediaSrc = Join-Path $PSScriptRoot 'media'
$mediaDst = Join-Path $Root 'pages\archived-static\js'
if (Test-Path $mediaSrc) {
    New-Item -ItemType Directory -Force -Path $mediaDst | Out-Null
    foreach ($clip in 'event-a.mp4', 'event-b.mp4', 'event-c.mp4') {
        $from = Join-Path $mediaSrc $clip
        $to = Join-Path $mediaDst $clip
        if (-not (Test-Path $from)) { continue }
        if ((Test-Path $to) -and ((Get-Item $to).Length -eq (Get-Item $from).Length)) { continue }
        Copy-Item $from $to -Force
        Write-Host "event clip installed: $clip"
        $changed++
    }
}

# 6. Center the remaining footer item
$rule = "`n.container-footer ul{justify-content:center !important;}`n"
foreach ($bin in Get-ChildItem $cache -File -Filter '*.bin') {
    $typeFile = [IO.Path]::ChangeExtension($bin.FullName, '.type')
    if (-not (Test-Path $typeFile)) { continue }
    if ((Get-Content $typeFile -Raw).Trim() -ne 'text/css') { continue }
    $text = [IO.File]::ReadAllText($bin.FullName)
    if (-not $text.Contains('container-footer')) { continue }
    if ($text.Contains('.container-footer ul{justify-content:center')) { continue }
    if (Save-File $bin.FullName ($text + $rule) $text) {
        Write-Host "footer centred: $($bin.Name)"
        $changed++
    }
}

# 7. Privacy panel copy: Ryzon does not sell or share data
foreach ($hit in Get-ChildItem $cache -File -Filter '*.bin' | Select-String -Pattern '"Title.NoGpcDetected"' -SimpleMatch -List) {
    $text = [IO.File]::ReadAllText($hit.Path)
    $n = $text.Replace('"Title.NoGpcDetected":"No opt out signal currently detected"', '"Title.NoGpcDetected":"Ryzon doesn''t use your data"')
    $n = $n.Replace('"Body.GpcMissingSettingIneligible":"You can use the Global Privacy Control (GPC) to opt-out of the sale and sharing of your personal information from your browser. No GPC signal is currently detected.{lineBreak}{lineBreak}{aTagStart}Learn more{aTagEnd} about Ryzon ads preferences."', '"Body.GpcMissingSettingIneligible":"We don''t sell or share your personal information and we don''t use it for advertising, so there is nothing to opt out of.{lineBreak}{lineBreak}No action is needed."')
    if (Save-File $hit.Path $n $text) {
        Write-Host "privacy copy updated: $($hit.Filename)"
        $changed++
    }
}

# 8. -Bust: bump the ?v= query on cached js/css URLs in the captures.
# The site sits behind a Cloudflare tunnel that caches text assets for 4h on the
# URL alone, so edited bundles are invisible until the URL changes.
if ($Bust) {
    $capRoot = Join-Path $Root 'reference\captures\2026-live'
    $urlRe = [regex]'(https://(?:js|css)\.rbxcdn\.com/[^"''\s>]+)'
    $verRe = [regex]'\?v=(\d+)'
    $pages = 0
    foreach ($f in Get-ChildItem $capRoot -Recurse -Filter 'page.html') {
        $text = [IO.File]::ReadAllText($f.FullName)
        $n = $urlRe.Replace($text, [System.Text.RegularExpressions.MatchEvaluator] {
            param($m)
            $u = $m.Value
            if ($verRe.IsMatch($u)) { return $verRe.Replace($u, { param($v) '?v=' + ([int]$v.Groups[1].Value + 1) }) }
            if ($u.Contains('?')) { return $u }
            return $u + '?v=1'
        })
        if ($n -ne $text) { [IO.File]::WriteAllText($f.FullName, $n); $pages++ }
    }
    Write-Host "cache-bust bumped in $pages pages"
    $changed++
}

# -Check: marker check only (a real parse test needs node --check, which the VPS lacks)
if ($Check) {
    foreach ($hit in Get-ChildItem $cache -File -Filter '*.bin' | Select-String -Pattern 'alt:"The Great Build"' -SimpleMatch -List) {
        $t = [IO.File]::ReadAllText($hit.Path)
        Write-Host ("{0}`n  card={1} newsroom={2} giftcards={3}" -f $hit.Filename,
            $t.Contains('/cdn/js/event-a.mp4'), $t.Contains('Label.Newsroom'), $t.Contains('Label.GiftCards'))
    }
}

if ($changed -eq 0) { Write-Host 'chrome already up to date' } else { Write-Host "files changed: $changed" }
