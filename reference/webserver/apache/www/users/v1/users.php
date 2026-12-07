<?php
header('Content-Type: application/json');
require_once dirname(__FILE__) . '/../../config/user.php';
$localUser = localUserConfig();

function DieOnBadInts($number) {
    if (!is_numeric($number)) {
        http_response_code(400);
        die();
    }
    if (!preg_match('/^[0-9]+$/', $number)) {
        http_response_code(400);
        die();
    }
}

$uri = strtok($_SERVER['REQUEST_URI'], '?');

// ─── POST /v1/users (batch user ID lookup) ───────────────────────────────────

if ($uri === '/v1/users' && $_SERVER['REQUEST_METHOD'] === 'POST') {
    $inputBody = file_get_contents('php://input');
    if (strlen($inputBody) >= 2 && ord($inputBody[0]) === 0x1f && ord($inputBody[1]) === 0x8b) {
        $decoded = @gzdecode($inputBody);
        if ($decoded !== false) $inputBody = $decoded;
    }
    $data = json_decode($inputBody, true);
    $requestedId = isset($data['userIds'][0]) ? (int)$data['userIds'][0] : $localUser['id'];

    if ($requestedId === (int)$localUser['id']) {
        http_response_code(200);
        die(json_encode(array('data' => array(array(
            'id' => $localUser['id'],
            'name' => $localUser['username'],
            'displayName' => $localUser['displayName'],
            'hasVerifiedBadge' => $localUser['hasVerifiedBadge']
        )))));
    }

    $ch = curl_init();
    curl_setopt($ch, CURLOPT_URL,            'https://users.roblox.com/v1/users');
    curl_setopt($ch, CURLOPT_POST,           true);
    curl_setopt($ch, CURLOPT_POSTFIELDS,     $inputBody);
    curl_setopt($ch, CURLOPT_HTTPHEADER,     array('Content-Type: application/json'));
    curl_setopt($ch, CURLOPT_RETURNTRANSFER, true);
    curl_setopt($ch, CURLOPT_CONNECTTIMEOUT, 10);
    curl_setopt($ch, CURLOPT_TIMEOUT,        60);
    curl_setopt($ch, CURLOPT_SSL_VERIFYHOST, 0);
    curl_setopt($ch, CURLOPT_SSL_VERIFYPEER, 0);
    $response = curl_exec($ch);
    curl_close($ch);

    $parsed = json_decode($response, true);
    if ($response !== false && isset($parsed['data']) && count($parsed['data']) > 0) {
        http_response_code(200);
        die($response);
    }

    // Fallback
    http_response_code(200);
    die(json_encode(array('data' => array(array(
        'id' => $requestedId,
        'name' => 'Player',
        'displayName' => 'Player',
        'hasVerifiedBadge' => false
    )))));
}

// ─── /v1/users/authenticated/* ───────────────────────────────────────────────

if (strpos($uri, '/v1/users/authenticated') === 0) {
    require_once dirname(__FILE__) . '/../../shared/auth_helper.php';
    $user = get_authenticated_user();

    $authedPath = substr($uri, strlen('/v1/users/authenticated'));

    if ($authedPath === '' || $authedPath === '/') {
        if (!$user) {
            http_response_code(401);
            die('{"errors":[{"code":0,"message":"Authentication cookie is empty"}]}');
        }
        http_response_code(200);
        die('{"id":' . $user['id'] . ',"name":"' . $user['name'] . '","displayName":"' . $user['display_name'] . '"}');
    }

    if ($authedPath === '/app-launch-info') {
        if (!$user) {
            http_response_code(401);
            die('{"errors":[{"code":0,"message":"Authentication cookie is empty"}]}');
        }
        http_response_code(200);
        die('{"ageBracket":0,"countryCode":"US","isPremium":false,"id":' . $user['id'] . ',"name":"' . $user['name'] . '","displayName":"' . $user['display_name'] . '"}');
    }

    if ($authedPath === '/roles') {
        if (!$user) {
            http_response_code(401);
            die('{"errors":[{"code":0,"message":"Authentication cookie is empty"}]}');
        }
        http_response_code(200);
        die('{"roles":[]}');
    }

    http_response_code(200);
    die('{}');
}

// ─── /v1/users/<userId>/* ────────────────────────────────────────────────────

if (strpos($uri, '/v1/users/') !== 0) {
    http_response_code(400);
    die();
}

$URIContent = explode('/', substr($uri, 10));
$ParsedUserId = (string)$URIContent[0];
DieOnBadInts($ParsedUserId);

$prefix = '/v1/users/' . $ParsedUserId . '/';
$ApiPath = '';
if (substr($uri, 0, strlen($prefix)) == $prefix) {
    $ApiPath = substr($uri, strlen($prefix));
}

switch (true) {
    case $ApiPath === '':
        http_response_code(200);
        $isLocalUser = ((int)$ParsedUserId === (int)$localUser['id']);
        die(json_encode(array(
            'id' => (int)$ParsedUserId,
            'name' => $isLocalUser ? $localUser['username'] : 'Player',
            'displayName' => $isLocalUser ? $localUser['displayName'] : 'Player',
            'description' => '',
            'created' => '2015-01-01T00:00:00Z',
            'isBanned' => false,
            'hasVerifiedBadge' => $isLocalUser ? $localUser['hasVerifiedBadge'] : false
        )));

    case strpos($ApiPath, 'items/gamepass/') === 0:
        $GamePassId = substr($ApiPath, strlen('items/gamepass/'));
        DieOnBadInts($GamePassId);
        if (file_exists($_SERVER['DOCUMENT_ROOT'] . '/purchasedassets/' . $ParsedUserId . '/' . $GamePassId)) {
            $JsonString = '{"type":"GamePass","id":' . $GamePassId . ',"name":"test","instanceId":null}';
        } else {
            $JsonString = '';
        }
        http_response_code(200);
        die('{"previousPageCursor":null,"nextPageCursor":null,"data":[' . $JsonString . ']}');

    default:
        http_response_code(404);
        die('{"errors":[{"code":0,"message":"Not found"}]}');
}
?>
