<?php
header('Content-Type: application/json');
echo json_encode([
    "universe" => [
        "Id" => 1,
        "RootPlaceId" => 1,
        "Name" => "My Revival Game",
        "IsArchived" => false,
        "CreatorType" => "User",
        "CreatorTargetId" => 1,
        "PrivacyType" => "Public",
        "Created" => "2013-11-01T08:47:14.07+00:00",
        "Updated" => "2023-05-02T22:03:01.107+00:00"
    ],
    "teamCreateEnabled" => false,
    "place" => [
        "Creator" => [
            "CreatorType" => "User",
            "CreatorTargetId" => 1
        ]
    ]
]);
?>
