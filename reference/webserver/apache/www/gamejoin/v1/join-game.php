<?php
header('Content-Type: application/json');

$body = json_decode(file_get_contents('php://input'), true);
$placeId = isset($body['placeId']) ? intval($body['placeId']) : 1;
$gameJoinAttemptId = isset($body['gameJoinAttemptId']) ? $body['gameJoinAttemptId'] : '00000000-0000-0000-0000-000000000000';

require_once dirname(__FILE__) . '/../../config/user.php';
$userConfig = localUserConfig();
$userId = isset($_COOKIE['userid']) ? intval($_COOKIE['userid']) : $userConfig['id'];
$username = isset($_COOKIE['username']) ? $_COOKIE['username'] : $userConfig['username'];
$displayName = $userConfig['displayName'];
require_once dirname(__FILE__) . '/../../apis/marketplace-session.php';
marketplaceJoinSession(array('playerId' => (string)$userId, 'placeId' => (string)$placeId));

function randomToken() {
    return sha1(uniqid(mt_rand(), true) . microtime());
}

$ticket = randomToken();
$sessionId = randomToken();

$response = array(
    "jobId" => $gameJoinAttemptId,
    "status" => 2,
    "joinScriptUrl" => "https://assetgame.rbolock.tk/game/join.php?placeId=" . $placeId . "&ticket=" . $ticket,
    "authenticationUrl" => "https://assetgame.rbolock.tk/game/join.php",
    "authenticationTicket" => $ticket,
    "message" => null,
    "joinScript" => array(
        "ClientPort" => 0,
        "MachineAddress" => "127.0.0.1",
        "ServerPort" => 53640,
        "ServerConnections" => array(
            array("Address" => "127.0.0.1", "Port" => 53640)
        ),
        "DirectServerReturn" => true,
        "PepperId" => 1701041219,
        "TokenValue" => "WbTnhqvC68TN2/lveKnrgA==",
        "PingUrl" => "",
        "PingInterval" => 120,
        "UserName" => $username,
        "DisplayName" => $displayName,
        "HasVerifiedBadge" => $userConfig['hasVerifiedBadge'],
        "SeleniumTestMode" => false,
        "UserId" => $userId,
        "RobloxLocale" => "en_us",
        "GameLocale" => "en_us",
        "SuperSafeChat" => false,
        "FlexibleChatEnabled" => false,
        "CharacterAppearance" => "https://avatar.rbolock.tk/v1/avatar-fetch?userId=" . $userId . "&placeId=" . $placeId,
        "ClientTicket" => $ticket,
        "GameId" => $gameJoinAttemptId,
        "PlaceId" => $placeId,
        "BaseUrl" => "https://www.rbolock.tk/",
        "ChatStyle" => "ClassicAndBubble",
        "CreatorId" => 1,
        "CreatorTypeEnum" => "User",
        "MembershipType" => "None",
        "AccountAge" => 1000,
        "CookieStoreFirstTimePlayKey" => "rbx_evt_ftp",
        "CookieStoreFiveMinutePlayKey" => "rbx_evt_fmp",
        "CookieStoreEnabled" => false,
        "IsUnknownOrUnder13" => false,
        "GameChatType" => "AllUsers",
        "SessionId" => $sessionId,
        "AnalyticsSessionId" => $sessionId,
        "DataCenterId" => 370,
        "UniverseId" => 1,
        "FollowUserId" => 0,
        "characterAppearanceId" => $userId,
        "CountryCode" => "US",
        "AlternateName" => "",
        "RandomSeed1" => "",
        "ClientPublicKeyData" => "Test",
        "RccVersion" => "0.671.0.6710816",
        "ChannelName" => "",
        "VerifiedAMP" => 1,
        "PrivateServerOwnerID" => 0,
        "PrivateServerID" => ""
    )
);

echo json_encode($response);
