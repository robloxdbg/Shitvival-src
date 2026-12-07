<?php
header('Content-Type: application/json');

$uri = strtok($_SERVER['REQUEST_URI'], '?');

// Default image URL — points to a placeholder served from your own server
// The client rejects the raw /Images/*.png URL as a ContentProvider id.
// Serve the same local fallback through the thumbnail-compatible route.
define('THUMB_URL', 'https://assetgame.rbolock.tk/thumbs/asset.ashx?assetid=1&default=thumb&x=512&y=512&format=png');
define('ICON_URL',  'https://assetgame.rbolock.tk/thumbs/asset.ashx?assetid=1&default=icon&x=150&y=150&format=png');
define('THUMB_RBX', 'rbxthumb://type=GameThumbnail&id=1&w=150&h=150');
define('ICON_RBX',  'rbxthumb://type=GameIcon&id=1&w=150&h=150');
define('GAME_NAME', 'My Revival Game');

function homeGameIconAssetId($universeId) {
    if ((string)$universeId === '1') return null;
    static $icons = null;
    if ($icons === null) {
        $icons = array();
        $path = dirname(__FILE__) . '/../apis/home-games.json';
        if (is_file($path)) {
            $config = json_decode(file_get_contents($path), true);
            if (is_array($config) && isset($config['games']) && is_array($config['games'])) {
                foreach ($config['games'] as $game) {
                    if (is_array($game) && isset($game['universeId'], $game['iconImageAssetId'])) {
                        $icons[(string)$game['universeId']] = (string)$game['iconImageAssetId'];
                    }
                }
            }
        }
    }
    return isset($icons[(string)$universeId]) ? $icons[(string)$universeId] : null;
}

function decodeThumbnailBatchBody($raw) {
    $candidates = array($raw);

    // Roblox may compress HttpRequest bodies. PHP does not decode request
    // Content-Encoding automatically, so try the common zlib encodings.
    if (function_exists('gzdecode')) {
        $decoded = @gzdecode($raw);
        if ($decoded !== false) $candidates[] = $decoded;
    }
    if (function_exists('gzuncompress')) {
        $decoded = @gzuncompress($raw);
        if ($decoded !== false) $candidates[] = $decoded;
    }
    if (function_exists('gzinflate')) {
        $decoded = @gzinflate($raw);
        if ($decoded !== false) $candidates[] = $decoded;
        if (strlen($raw) > 2) {
            $decoded = @gzinflate(substr($raw, 2));
            if ($decoded !== false) $candidates[] = $decoded;
        }
    }

    foreach ($candidates as $candidate) {
        $body = json_decode($candidate, true, 512, JSON_BIGINT_AS_STRING);
        if (!is_array($body)) continue;
        // Accept both Roblox's normal top-level array and wrapper variants.
        if (isset($body['requests']) && is_array($body['requests'])) {
            return $body['requests'];
        }
        return $body;
    }
    return array();
}

function assetThumbnailUrl($assetId) {
    $assetId = trim((string)$assetId);
    if ($assetId === '' || !preg_match('/^\d+$/', $assetId)) return THUMB_URL;
    return 'https://assetgame.rbolock.tk/thumbs/asset.ashx?assetid='
        . rawurlencode($assetId) . '&x=150&y=150&format=png';
}

function gamePassIconAssetId($gamePassId) {
    $gamePassId = trim((string)$gamePassId);
    if ($gamePassId === '' || !preg_match('/^\d+$/', $gamePassId)) return null;

    static $icons = null;
    if ($icons === null) {
        $icons = array();
        $paths = array(
            dirname(__FILE__) . '/../apis/marketplace-cache.json',
            dirname(__FILE__) . '/../apis/gamepasses.json'
        );

        foreach ($paths as $path) {
            if (!is_file($path)) continue;
            $document = json_decode(file_get_contents($path), true);
            if (!is_array($document)) continue;

            $collections = array();
            if (isset($document['gamePasses']) && is_array($document['gamePasses'])) {
                $collections[] = $document['gamePasses'];
            }
            if (isset($document['passes']) && is_array($document['passes'])) {
                $collections[] = $document['passes'];
            }

            foreach ($collections as $collection) {
                foreach ($collection as $key => $entry) {
                    if (!is_array($entry)) continue;

                    $entryId = null;
                    foreach (array('TargetId', 'GamePassId', 'gamePassId', 'Id', 'id') as $field) {
                        if (isset($entry[$field]) && preg_match('/^\d+$/', (string)$entry[$field])) {
                            $entryId = (string)$entry[$field];
                            break;
                        }
                    }
                    if ($entryId === null && preg_match('/^\d+$/', (string)$key)) {
                        $entryId = (string)$key;
                    }
                    if ($entryId === null) continue;

                    $iconAssetId = null;
                    foreach (array(
                        'IconImageAssetId',
                        'iconImageAssetId',
                        'DisplayIconImageAssetId',
                        'displayIconImageAssetId',
                        'displayIcon'
                    ) as $field) {
                        if (isset($entry[$field]) && preg_match('/^\d+$/', (string)$entry[$field])) {
                            $iconAssetId = (string)$entry[$field];
                            break;
                        }
                    }
                    if ($iconAssetId !== null) {
                        $icons[$entryId] = $iconAssetId;
                    }
                }
            }
        }
    }

    return isset($icons[$gamePassId]) ? $icons[$gamePassId] : null;
}

function gamePassThumbnailUrl($gamePassId) {
    $gamePassId = trim((string)$gamePassId);
    if ($gamePassId === '' || !preg_match('/^\d+$/', $gamePassId)) return ICON_URL;
    return 'https://assetgame.rbolock.tk/thumbs/asset.ashx?gamepassid='
        . rawurlencode($gamePassId) . '&x=150&y=150&format=png';
}

function avatarHeadshotUrl($userId) {
    $userId = trim((string)$userId);
    if ($userId === '' || !preg_match('/^\d+$/', $userId)) return ICON_URL;
    return 'https://assetgame.rbolock.tk/thumbs/asset.ashx?userid='
        . rawurlencode($userId) . '&x=150&y=150&format=png';
}

function avatarFullBodyUrl($userId) {
    $userId = trim((string)$userId);
    if ($userId === '' || !preg_match('/^\d+$/', $userId)) return THUMB_URL;
    return 'https://assetgame.rbolock.tk/thumbs/asset.ashx?userid='
        . rawurlencode($userId) . '&type=avatar&x=420&y=420&format=png';
}

function thumbnailJson($value) {
    $json = json_encode($value);
    // Keep large Roblox ids as strings inside PHP, then emit the numeric JSON
    // shape expected by the thumbnail client without losing any digits.
    return preg_replace('/("targetId"\s*:)"(\d+)"/', '$1$2', $json);
}

// POST /v1/batch — batch thumbnail requests
if ($_SERVER['REQUEST_METHOD'] === 'POST' && $uri === '/v1/batch') {
    $body = decodeThumbnailBatchBody(file_get_contents('php://input'));
    $results = array();
    if (is_array($body)) {
        foreach ($body as $req) {
            if (!is_array($req)) continue;
            $type = isset($req['type']) ? $req['type'] : '';
            $targetId = isset($req['targetId']) ? $req['targetId'] : 0;
            if (stripos($type, 'AvatarHeadShot') !== false) {
                $imageUrl = avatarHeadshotUrl($targetId);
            } elseif (strcasecmp($type, 'Avatar') === 0
                || stripos($type, 'AvatarFullBody') !== false) {
                $imageUrl = avatarFullBodyUrl($targetId);
            } elseif (stripos($type, 'GameIcon') !== false
                || stripos($type, 'GameThumbnail') !== false) {
                $iconAssetId = homeGameIconAssetId($targetId);
                $isGameThumbnail = stripos($type, 'GameThumbnail') !== false;
                $imageUrl = $iconAssetId !== null
                    ? assetThumbnailUrl($iconAssetId)
                    : ($isGameThumbnail ? THUMB_URL : ICON_URL);
            } elseif (stripos($type, 'GamePass') !== false) {
                $imageUrl = gamePassThumbnailUrl($targetId);
            } elseif (stripos($type, 'asset') !== false) {
                $imageUrl = assetThumbnailUrl($targetId);
            } else {
                $imageUrl = (stripos($type, 'Icon') !== false) ? ICON_URL : THUMB_URL;
            }
            $results[] = array(
                'requestId'  => isset($req['requestId']) ? $req['requestId'] : '0',
                'errorCode'  => 0,
                'errorMessage' => '',
                'targetId'   => $targetId,
                'state'      => 'Completed',
                'imageUrl'   => $imageUrl
            );
        }
    }
    die(thumbnailJson(array('data' => $results)));
}

// GET /v1/users/avatar
if ($uri === '/v1/users/avatar') {
    $userIds = isset($_GET['userIds']) ? explode(',', $_GET['userIds']) : array();
    $results = array();
    foreach ($userIds as $uid) {
        $uid = trim((string)$uid);
        if (!preg_match('/^\d+$/', $uid) || $uid === '0') continue;
        $results[] = array(
            'targetId' => $uid,
            'state' => 'Completed',
            'imageUrl' => avatarFullBodyUrl($uid)
        );
    }
    die(thumbnailJson(array('data' => $results)));
}

// GET /v1/users/avatar-headshot
if (strpos($uri, '/v1/users/avatar-headshot') !== false) {
    $userIds = isset($_GET['userIds']) ? explode(',', $_GET['userIds']) : array();
    $results = array();
    foreach ($userIds as $uid) {
        $uid = trim((string)$uid);
        if (!preg_match('/^\d+$/', $uid) || $uid === '0') continue;
        $results[] = array(
            'targetId' => $uid,
            'state' => 'Completed',
            'imageUrl' => avatarHeadshotUrl($uid)
        );
    }
    die(thumbnailJson(array('data' => $results)));
}

// GET /v1/game-passes — game-pass thumbnails used by rbxthumb://type=GamePass
if ($uri === '/v1/game-passes') {
    $gamePassIds = isset($_GET['gamePassIds'])
        ? explode(',', (string)$_GET['gamePassIds'])
        : (isset($_GET['id']) ? array($_GET['id']) : array());
    $results = array();

    foreach ($gamePassIds as $gamePassId) {
        $gamePassId = trim((string)$gamePassId);
        if ($gamePassId === '' || !preg_match('/^\d+$/', $gamePassId)) continue;
        $results[] = array(
            'targetId' => $gamePassId,
            'state' => 'Completed',
            'imageUrl' => gamePassThumbnailUrl($gamePassId)
        );
    }

    die(thumbnailJson(array('data' => $results)));
}

// GET /v1/games/icons/v2
if (strpos($uri, '/v1/games/icons') !== false) {
    $universeIds = isset($_GET['universeIds']) ? explode(',', $_GET['universeIds']) : array(1);
    $results = array();
    foreach ($universeIds as $uid) {
        $iconAssetId = homeGameIconAssetId($uid);
        $results[] = array(
            'targetId' => (int)$uid,
            'state'    => 'Completed',
            'imageUrl' => $iconAssetId !== null
                ? assetThumbnailUrl($iconAssetId) : ICON_RBX
        );
    }
    die(json_encode(array('data' => $results)));
}

// GET /v1/games/multiget/thumbnails
if (strpos($uri, '/v1/games/multiget/thumbnails') !== false) {
    $universeIds = isset($_GET['universeIds']) ? explode(',', $_GET['universeIds']) : array(1);
    $results = array();
    foreach ($universeIds as $uid) {
        $results[] = array(
            'universeId' => (int)$uid,
            'error'      => null,
            'thumbnails' => array(
                array(
                    'targetId' => (int)$uid,
                    'state'    => 'Completed',
                    'imageUrl' => THUMB_RBX
                )
            )
        );
    }
    die(json_encode(array('data' => $results)));
}

// GET /v1/places/gameicons
if (strpos($uri, '/v1/places/gameicons') !== false) {
    $placeIds = isset($_GET['placeIds']) ? explode(',', $_GET['placeIds']) : array(1);
    $results = array();
    foreach ($placeIds as $pid) {
        $results[] = array(
            'targetId' => (int)$pid,
            'state'    => 'Completed',
            'imageUrl' => ICON_RBX
        );
    }
    die(json_encode(array('data' => $results)));
}

// GET /v1/assets — asset thumbnails
if (strpos($uri, '/v1/assets') !== false) {
    $assetIds = isset($_GET['assetIds']) ? explode(',', $_GET['assetIds']) : array(1);
    $results = array();
    foreach ($assetIds as $aid) {
        $results[] = array(
            'targetId' => ctype_digit((string)$aid) ? (string)$aid : 0,
            'state'    => 'Completed',
            'imageUrl' => assetThumbnailUrl($aid)
        );
    }
    die(thumbnailJson(array('data' => $results)));
}

// Fallback — return empty data
http_response_code(200);
die('{"data":[]}');