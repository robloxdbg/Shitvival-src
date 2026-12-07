<?php
header('Content-Type: application/json');

// Client must GET this endpoint
if ($_SERVER['REQUEST_METHOD'] !== 'GET') {
    http_response_code(405);
    die('{"errors":[{"code":0,"message":"Method not allowed"}]}');
}

// Return your pinned 2024 version so the client never tries to update
http_response_code(200);
die('{
    "version": "0.619.0.6190508",
    "clientVersionUpload": "version-8764cc9c84a5459a",
    "bootstrapperVersion": "0.619.0.6190508",
    "nextClientVersionUpload": null,
    "nextClientVersion": null
}');