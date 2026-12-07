<?php
date_default_timezone_set('UTC');
header('Content-Type: application/json');

$uri = strtok($_SERVER['REQUEST_URI'], '?');
$uri = '/' . ltrim($uri, '/');
$method = $_SERVER['REQUEST_METHOD'];

// Helper to get raw request body
$inputBody = file_get_contents('php://input');

// 1. GET /v1/user/universes (lists universes owned by user)
if (preg_match('#^/v1/user/universes$#i', $uri)) {
    echo json_encode([
        "data" => [
            [
                "id" => 1,
                "name" => "My Revival Game",
                "description" => "Welcome to the revival server!",
                "rootPlaceId" => 1,
                "isActive" => true,
                "isArchived" => false,
                "creatorType" => "User",
                "creatorTargetId" => 1,
                "created" => "2015-01-01T00:00:00Z",
                "updated" => "2015-01-01T00:00:00Z"
            ]
        ]
    ]);
    exit();
}

// 2. GET /v1/universes/(\d+)/places (lists places in universe)
if (preg_match('#^/v1/universes/(\d+)/places$#i', $uri, $matches)) {
    $universeId = (int)$matches[1];
    echo json_encode([
        "data" => [
            [
                "id" => $universeId, // Use universeId as placeId for convenience
                "universeId" => $universeId,
                "name" => "My Revival Game",
                "description" => "Welcome to the revival server!",
                "isRootPlace" => true
            ]
        ]
    ]);
    exit();
}

// 3. GET /v1/places/(\d+)/published (checks if published)
if (preg_match('#^/v1/places/(\d+)/published$#i', $uri, $matches)) {
    echo json_encode([
        "isPublished" => true
    ]);
    exit();
}

// 4. GET /v1/places/(\d+) (returns place info)
if (preg_match('#^/v1/places/(\d+)$#i', $uri, $matches)) {
    $placeId = (int)$matches[1];
    echo json_encode([
        "id" => $placeId,
        "universeId" => $placeId, // Impersonate same universe ID
        "name" => "My Revival Game",
        "description" => "Welcome to the revival server!",
        "isRootPlace" => true
    ]);
    exit();
}

// 5. POST /v1/places/(\d+)/versions (publishes place file)
if (preg_match('#^/v1/places/(\d+)/versions$#i', $uri, $matches)) {
    echo '{}';
    exit();
}

// 6. POST /v1/universes/create (mock universe creation)
if (preg_match('#^/v1/universes/create$#i', $uri)) {
    echo json_encode([
        "universeId" => 1,
        "rootPlaceId" => 1
    ]);
    exit();
}

// 7. POST /v1/universes/(\d+)/places (mock place creation)
if (preg_match('#^/v1/universes/(\d+)/places$#i', $uri, $matches)) {
    $universeId = (int)$matches[1];
    echo json_encode([
        "placeId" => $universeId
    ]);
    exit();
}

// 8. GET/PATCH /v1/universes/(\d+)/configuration AND /v2/universes/(\d+)/configuration
if (preg_match('#^/v[12]/universes/(\d+)/configuration$#i', $uri, $matches)) {
    $universeId = (int)$matches[1];
    echo json_encode([
        "allowPrivateServers" => false,
        "privateServerPrice" => null,
        //"isMeshTextureApiAccessAllowed" => true,
        "isRewardedOnDemandAdsAllowed" => false,
        "id" => $universeId,
        "name" => "My Revival Game",
        "universeAvatarType" => "PlayerChoice",
        "universeScaleType" => "AllScales",
        "universeAnimationType" => "PlayerChoice",
        "universeCollisionType" => "OuterBox",
        "universeBodyType" => "Standard",
        "universeJointPositioningType" => "ArtistIntent",
        "isArchived" => false,
        "isFriendsOnly" => false,
        "genre" => "All",
        "playableDevices" => ["Computer", "Phone", "Tablet"],
        "isForSale" => false,
        "price" => 0,
        "isStudioAccessToApisAllowed" => true,
        "privacyType" => "Private",
        "isForSaleInFiat" => false,
        "fiatBasePriceId" => null,
        "fiatModerationStatus" => "NotModerated",
        "audiences" => [1]
    ]);
    exit();
}

// Default fallback
http_response_code(200);
echo '{}';
exit();
?>