<?php
header('Content-Type: application/json');

if ($_SERVER['REQUEST_METHOD'] !== 'GET') {
    http_response_code(405);
    die('{"errors":[{"code":0,"message":"Method not allowed"}]}');
}

// Validate the auth ticket from the request header
$ticket = isset($_SERVER['HTTP_RBXAUTHENTICATIONTICKET']) ? $_SERVER['HTTP_RBXAUTHENTICATIONTICKET'] : null;
if (!$ticket) {
    http_response_code(401);
    die('{"errors":[{"code":0,"message":"Unauthorized"}]}');
}

require_once dirname(__FILE__) . '/../../shared/auth_helper.php';

$user_id = validate_auth_ticket($ticket);
if (!$user_id) {
    http_response_code(401);
    die('{"errors":[{"code":0,"message":"Invalid or expired ticket"}]}');
}

$placeId = isset($_GET['placeId']) ? (int)$_GET['placeId'] : 0;
if (!$placeId) {
    http_response_code(400);
    die('{"errors":[{"code":0,"message":"Missing placeId"}]}');
}

// Generate a one time join ticket
$joinTicket = sha1(uniqid(mt_rand(), true) . $user_id . microtime());

http_response_code(200);
die('{
    "jobId": "f8a9c0b7-df1a-4eed-b9e3-2c08a38b3a77",
    "status": 2,
    "joinScriptUrl": "https://assetgame.rbolock.tk/game/join.php?placeId=' . $placeId . '&ticket=' . $joinTicket . '",
    "authenticationUrl": "https://assetgame.rbolock.tk/game/PlaceLauncher.php",
    "authenticationTicket": "' . $joinTicket . '",
    "message": null
}');