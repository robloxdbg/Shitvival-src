<?php
header('Content-Type: application/json');

$placeId = isset($_GET['placeId']) ? intval($_GET['placeId']) : 1;
$ticket = isset($_GET['ticket']) ? $_GET['ticket'] : '';

$userId = isset($_COOKIE['userid']) ? intval($_COOKIE['userid']) : 139397628;
$username = isset($_COOKIE['username']) ? $_COOKIE['username'] : "Synthle";

function randomToken() {
    return sha1(uniqid(mt_rand(), true) . microtime());
}

function randomBase64() {
    $bytes = '';
    for ($i = 0; $i < 16; $i++) {
        $bytes .= chr(mt_rand(0, 255));
    }
    return base64_encode($bytes);
}

// The client fetches this URL and expects the raw joinScript object directly
// No status wrapper - just the joinScript fields at the top level
$joinScript = array(
    "ClientPort" => 0,
    "MachineAddress" => "127.0.0.1",
    "ServerPort" => 53640,
    "ServerConnections" => array(
        array("Address" => "127.0.0.1", "Port" => 53640)
    ),
    "UdmuxEndpoints" => array(
        array("Address" => "127.0.0.1", "Port" => 53640)
    ),
    "DirectServerReturn" => true,
    "PepperId" => mt_rand(1000000000, 2000000000),
    "TokenValue" => randomBase64(),
    "PingUrl" => "",
    "PingInterval" => 120,
    "UserName" => $username,
    "DisplayName" => $username,
    "HasVerifiedBadge" => false,
    "SeleniumTestMode" => false,
    "UserId" => $userId,
    "RobloxLocale" => "en_us",
    "GameLocale" => "en_us",
    "SuperSafeChat" => false,
    "FlexibleChatEnabled" => false,
    "CharacterAppearance" => "https://avatar.rbolock.tk/v1/avatar-fetch?userId=" . $userId . "&placeId=" . $placeId,
    "ClientTicket" => $ticket,
    "GameId" => randomToken(),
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
    "SessionId" => randomToken(),
    "AnalyticsSessionId" => randomToken(),
    "DataCenterId" => "RBLXHUB",
    "UniverseId" => 1,
    "FollowUserId" => 0,
    "CountryCode" => "US",
    "AlternateName" => "",
    "RandomSeed1" => "",
    "ClientPublicKeyData" => "",
    "RccVersion" => "0.671.0.6710816",
    //"isMeshTextureApiAccessAllowed" => true,
    "ChannelName" => "",
    "VerifiedAMP" => 0,
    "PrivateServerOwnerID" => 0,
    "PrivateServerID" => ""
);

echo json_encode($joinScript);
