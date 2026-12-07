<?php

// CoreGui uses /thumbs/asset.ashx for purchase-prompt icons. Keep the image
// local after the first request so the prompt does not depend on Roblox CDN
// availability on every open.
$assetId = isset($_GET['assetid']) ? trim((string)$_GET['assetid']) : '';
$userId = isset($_GET['userid']) ? trim((string)$_GET['userid']) : '';
$gamePassId = isset($_GET['gamepassid']) ? trim((string)$_GET['gamepassid']) : '';
$isHeadshot = preg_match('/^[0-9]+$/', $userId) && $userId !== '0';
$isFullAvatar = $isHeadshot && isset($_GET['type']) && strtolower((string)$_GET['type']) === 'avatar';
$isGamePass = preg_match('/^[0-9]+$/', $gamePassId) && $gamePassId !== '0';
$targetId = $isGamePass ? $gamePassId : ($isHeadshot ? $userId : $assetId);
$cacheDir = __DIR__ . '/cache/' . ($isHeadshot
    ? ($isFullAvatar ? 'avatars' : 'headshots')
    : ($isGamePass ? 'gamepasses' : 'thumbnails'));
$defaultIcon = dirname(__DIR__) . '/Images/default-icon.png';
$defaultThumb = dirname(__DIR__) . '/Images/default-thumb.png';
$defaultImage = $defaultIcon;

function assetThumbOutput($path) {
    if (is_file($path) && filesize($path) > 0) {
        header('Content-Type: image/png');
        header('Cache-Control: public, max-age=86400');
        readfile($path);
        exit;
    }
}

if (!preg_match('/^[0-9]+$/', $targetId) || $targetId === '0') {
    assetThumbOutput($defaultImage);
    http_response_code(404);
    exit;
}

// ID 1 is the local revival's game/place. Never replace its configured
// defaults with a Roblox CDN image or a stale cached asset.
if (!$isHeadshot && !$isGamePass && $targetId === '1') {
    $defaultKind = isset($_GET['default'])
        ? strtolower(trim((string)$_GET['default']))
        : '';
    if ($defaultKind !== 'thumb' && $defaultKind !== 'icon') {
        $width = isset($_GET['x']) ? (int)$_GET['x'] : 150;
        $height = isset($_GET['y']) ? (int)$_GET['y'] : 150;
        $defaultKind = max($width, $height) >= 300 ? 'thumb' : 'icon';
    }
    assetThumbOutput($defaultKind === 'thumb' ? $defaultThumb : $defaultIcon);
    http_response_code(404);
    exit;
}

$cachePath = $cacheDir . '/' . $targetId . '.png';
assetThumbOutput($cachePath);

$metadataUrl = $isGamePass
    ? 'https://thumbnails.roblox.com/v1/game-passes?gamePassIds='
        . rawurlencode($targetId)
        . '&size=150x150&format=Png&isCircular=false'
    : ($isHeadshot
    ? 'https://thumbnails.roblox.com/v1/users/'
        . ($isFullAvatar ? 'avatar' : 'avatar-headshot')
        . '?userIds=' . rawurlencode($targetId)
        . '&size=' . ($isFullAvatar ? '420x420' : '150x150')
        . '&format=Png&isCircular=false'
    : 'https://thumbnails.roblox.com/v1/assets?assetIds='
        . rawurlencode($targetId) . '&size=150x150&format=Png&isCircular=false');
$curl = curl_init($metadataUrl);
curl_setopt_array($curl, array(
    CURLOPT_RETURNTRANSFER => true,
    CURLOPT_FOLLOWLOCATION => true,
    CURLOPT_CONNECTTIMEOUT => 3,
    CURLOPT_TIMEOUT => 8,
    CURLOPT_SSL_VERIFYHOST => 0,
    CURLOPT_SSL_VERIFYPEER => false,
    CURLOPT_HTTPHEADER => array('Accept: application/json'),
    CURLOPT_USERAGENT => 'Roblox/WinInetRobloxApp/0.735.0'
));
$metadataBody = curl_exec($curl);
$metadataStatus = (int)curl_getinfo($curl, CURLINFO_HTTP_CODE);
curl_close($curl);

$imageUrl = '';
if ($metadataBody !== false && $metadataStatus >= 200 && $metadataStatus < 300) {
    $metadata = json_decode($metadataBody, true);
    if (is_array($metadata) && isset($metadata['data'][0]['imageUrl'])) {
        $imageUrl = (string)$metadata['data'][0]['imageUrl'];
    }
}

if ($imageUrl !== '') {
    $curl = curl_init($imageUrl);
    curl_setopt_array($curl, array(
        CURLOPT_RETURNTRANSFER => true,
        CURLOPT_FOLLOWLOCATION => true,
        CURLOPT_CONNECTTIMEOUT => 3,
        CURLOPT_TIMEOUT => 8,
        CURLOPT_SSL_VERIFYHOST => 0,
        CURLOPT_SSL_VERIFYPEER => false,
        CURLOPT_USERAGENT => 'Roblox/WinInetRobloxApp/0.735.0'
    ));
    $imageBody = curl_exec($curl);
    $imageStatus = (int)curl_getinfo($curl, CURLINFO_HTTP_CODE);
    curl_close($curl);

    if ($imageBody !== false && $imageStatus >= 200 && $imageStatus < 300 && strlen($imageBody) > 0) {
        if (!is_dir($cacheDir)) @mkdir($cacheDir, 0755, true);
        @file_put_contents($cachePath, $imageBody, LOCK_EX);
        header('Content-Type: image/png');
        header('Cache-Control: public, max-age=86400');
        echo $imageBody;
        exit;
    }
}

assetThumbOutput($defaultImage);
http_response_code(404);
?>