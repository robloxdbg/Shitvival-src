<?php
header('Content-Type: application/json');

if ($_SERVER['REQUEST_METHOD'] !== 'GET') {
    http_response_code(405);
    die('{"errors":[{"code":0,"message":"Method not allowed"}]}');
}

// Placeholder game config — edit these to change your game
define('PLACE_ID', 1);
define('UNIVERSE_ID', 1);
define('GAME_NAME', 'RBLXHUB Forever');
define('GAME_DESC', 'RBLXHUB Forever');
define('CREATOR_NAME', 'Kanye');
define('CREATOR_ID', 28063804);

$uri = strtok($_SERVER['REQUEST_URI'], '?');

// GET /v1/games/sorts
if ($uri === '/v1/games/sorts') {
    die('{"sorts":[{"token":"featured_token","name":"Featured","displayName":"Featured","gameSetTypeId":3,"gameSetTargetId":null,"timeOptionsAvailable":false,"genreOptionsAvailable":false,"numberOfRows":1,"numberOfGames":1,"isDefaultSort":true,"contextUniverseId":null,"contextCountryRegionId":null,"tokenExpiryInSeconds":3600.0},{"token":"popular_token","name":"Popular","displayName":"Popular","gameSetTypeId":1,"gameSetTargetId":null,"timeOptionsAvailable":false,"genreOptionsAvailable":true,"numberOfRows":1,"numberOfGames":1,"isDefaultSort":false,"contextUniverseId":null,"contextCountryRegionId":null,"tokenExpiryInSeconds":3600.0}],"timeFilters":[{"token":"now_token","name":"Now","tokenExpiryInSeconds":3600.0},{"token":"pastday_token","name":"PastDay","tokenExpiryInSeconds":3600.0},{"token":"pastweek_token","name":"PastWeek","tokenExpiryInSeconds":3600.0},{"token":"pastmonth_token","name":"PastMonth","tokenExpiryInSeconds":3600.0},{"token":"alltime_token","name":"AllTime","tokenExpiryInSeconds":3600.0}],"genreFilters":[{"token":"all_token","name":"All","tokenExpiryInSeconds":3600.0}],"gameFilters":[{"token":"any_token","name":"Any","tokenExpiryInSeconds":3600},{"token":"classic_token","name":"Classic","tokenExpiryInSeconds":3600}],"pageContext":{"pageId":"cd6fbf71-f000-4fa5-8589-b4736bce4a2b","isSeeAllPage":null},"gameSortStyle":null}');
}

// GET /v1/games/list — real format from Roblox API
if ($uri === '/v1/games/list') {
    die('{"games":[{"creatorId":' . CREATOR_ID . ',"creatorName":"' . CREATOR_NAME . '","creatorType":"User","creatorHasVerifiedBadge":false,"totalUpVotes":1,"totalDownVotes":0,"universeId":' . UNIVERSE_ID . ',"name":"' . GAME_NAME . '","placeId":' . PLACE_ID . ',"playerCount":1,"imageToken":null,"isSponsored":false,"nativeAdData":"","isShowSponsoredLabel":false,"price":null,"analyticsIdentifier":null,"gameDescription":"' . GAME_DESC . '","genre":""}],"suggestedKeyword":null,"correctedKeyword":null,"filteredKeyword":null,"hasMoreRows":false,"nextPageExclusiveStartId":null,"featuredSearchUniverseId":null,"emphasis":false,"cutOffIndex":null,"algorithm":null,"algorithmQueryType":null,"suggestionAlgorithm":null,"relatedGames":[],"esDebugInfo":null}');
}

// GET /v1/games?universeIds=
if (isset($_GET['universeIds'])) {
    $universeIds = explode(',', $_GET['universeIds']);
    $games = array();
    foreach ($universeIds as $universeId) {
        if (!is_numeric($universeId)) continue;
        $universeId = (int)$universeId;
        $games[] = '{"id":' . $universeId . ',"rootPlaceId":' . PLACE_ID . ',"name":"' . GAME_NAME . '","description":"' . GAME_DESC . '","sourceName":"' . GAME_NAME . '","sourceDescription":"' . GAME_DESC . '","creator":{"id":' . CREATOR_ID . ',"name":"' . CREATOR_NAME . '","type":"User","isRNVAccount":false,"hasVerifiedBadge":false},"price":null,"allowedGearGenres":["All"],"allowedGearCategories":[],"isGenreEnforced":false,"copyingAllowed":false,"playing":1,"visits":1,"maxPlayers":50,"created":"2015-01-01T00:00:00Z","updated":"2015-01-01T00:00:00Z","studioAccessToApisAllowed":true,"createVipServersAllowed":false,"universeAvatarType":"PlayerChoice","genre":"All","genre_l1":"","genre_l2":"","isAllGenre":true,"isFavoritedByUser":false,"favoritedCount":0}';
    }
    die('{"data":[' . implode(',', $games) . ']}');
}

// GET /v1/games/<universeId>/servers/Public
if (preg_match('/^\/v1\/games\/(\d+)\/servers\/Public$/', $uri, $matches)) {
    die('{"previousPageCursor":null,"nextPageCursor":null,"data":[{"id":"f8a9c0b7-df1a-4eed-b9e3-2c08a38b3a77","maxPlayers":50,"playing":1,"playerTokens":[],"players":[],"fps":60,"ping":0}]}');
}

// The Home play button requests the current user's vote before rendering.
// A local experience has no stored vote, so return Roblox's neutral state.
if (preg_match('/^\/v1\/games\/(\d+)\/votes\/user$/', $uri, $matches)) {
    die('{"canVote":true,"userVote":null}');
}

// GET /v1/games/<universeId>
if (preg_match('/^\/v1\/games\/(\d+)$/', $uri, $matches)) {
    die('{"data":[{"id":' . (int)$matches[1] . ',"rootPlaceId":' . PLACE_ID . ',"name":"' . GAME_NAME . '","description":"' . GAME_DESC . '","creator":{"id":' . CREATOR_ID . ',"name":"' . CREATOR_NAME . '","type":"User","isRNVAccount":false,"hasVerifiedBadge":false},"price":null,"playing":1,"visits":1,"maxPlayers":50,"created":"2015-01-01T00:00:00Z","updated":"2015-01-01T00:00:00Z","universeAvatarType":"PlayerChoice","genre":"All","isAllGenre":true,"isFavoritedByUser":false,"favoritedCount":0}]}');
}

http_response_code(404);
die('{"errors":[{"code":0,"message":"Not found"}]}');
