<?php
header('Content-Type: application/json');

// Normalize double slashes in URI
$uri = strtok($_SERVER['REQUEST_URI'], '?');
$uri = '/' . ltrim($uri, '/');

// GET /v1/avatar-rules
if ($uri === '/v1/avatar-rules') {
    http_response_code(200);
    die('{"playerAvatarTypes":["R6","R15"],"scales":{"height":{"min":0.90,"max":1.05,"increment":0.01},"width":{"min":0.70,"max":1.0,"increment":0.01},"head":{"min":0.95,"max":1.0,"increment":0.01},"proportion":{"min":0.0,"max":1.0,"increment":0.01},"bodyType":{"min":0.0,"max":1.0,"increment":0.01}},"wearableAssetTypes":[{"maxNumber":1,"id":2,"name":"T-Shirt"},{"maxNumber":3,"id":8,"name":"Hat"},{"maxNumber":1,"id":11,"name":"Shirt"},{"maxNumber":1,"id":12,"name":"Pants"},{"maxNumber":1,"id":17,"name":"Head"},{"maxNumber":1,"id":18,"name":"Face"},{"maxNumber":1,"id":19,"name":"Gear"},{"maxNumber":1,"id":27,"name":"Torso"},{"maxNumber":1,"id":28,"name":"Right Arm"},{"maxNumber":1,"id":29,"name":"Left Arm"},{"maxNumber":1,"id":30,"name":"Left Leg"},{"maxNumber":1,"id":31,"name":"Right Leg"},{"maxNumber":1,"id":41,"name":"Hair Accessory"},{"maxNumber":1,"id":42,"name":"Face Accessory"},{"maxNumber":1,"id":43,"name":"Neck Accessory"},{"maxNumber":1,"id":44,"name":"Shoulder Accessory"},{"maxNumber":1,"id":45,"name":"Front Accessory"},{"maxNumber":1,"id":46,"name":"Back Accessory"},{"maxNumber":1,"id":47,"name":"Waist Accessory"},{"maxNumber":1,"id":48,"name":"Climb Animation"},{"maxNumber":1,"id":50,"name":"Fall Animation"},{"maxNumber":1,"id":51,"name":"Idle Animation"},{"maxNumber":1,"id":52,"name":"Jump Animation"},{"maxNumber":1,"id":53,"name":"Run Animation"},{"maxNumber":1,"id":54,"name":"Swim Animation"},{"maxNumber":1,"id":55,"name":"Walk Animation"},{"maxNumber":0,"id":61,"name":"Emote Animation"},{"maxNumber":1,"id":64,"name":"T-Shirt Accessory"},{"maxNumber":1,"id":65,"name":"Shirt Accessory"},{"maxNumber":1,"id":66,"name":"Pants Accessory"},{"maxNumber":1,"id":67,"name":"Jacket Accessory"},{"maxNumber":1,"id":68,"name":"Sweater Accessory"},{"maxNumber":1,"id":69,"name":"Shorts Accessory"},{"maxNumber":1,"id":70,"name":"Left Shoe Accessory"},{"maxNumber":1,"id":71,"name":"Right Shoe Accessory"},{"maxNumber":1,"id":72,"name":"Dress Skirt Accessory"},{"maxNumber":1,"id":76,"name":"Eyebrow Accessory"},{"maxNumber":1,"id":77,"name":"Eyelash Accessory"},{"maxNumber":1,"id":78,"name":"Mood Animation"},{"maxNumber":1,"id":79,"name":"Dynamic Head"},{"maxNumber":6,"id":88,"name":"Face Makeup"},{"maxNumber":6,"id":89,"name":"Lip Makeup"},{"maxNumber":6,"id":90,"name":"Eye Makeup"}],"proportionsAndBodyTypeEnabledForUser":true,"defaultClothingAssetLists":{"defaultShirtAssetIds":[855776103,855760101,855766176,855777286,855768342,855779323,855773575,855778084],"defaultPantAssetIds":[855783877,855780360,855781078,855782781,855781508,855785499,855782253,855784936]},"bundlesEnabledForUser":true,"emotesEnabledForUser":true}');
}

// GET /v1/avatar
if ($uri === '/v1/avatar') {
    http_response_code(200);
    die('{"scales":{"height":1.0,"width":1.0,"head":1.0,"depth":1.0,"proportion":0.0,"bodyType":0.0},"playerAvatarType":"R6","bodyColors":{"headColorId":1001,"torsoColorId":1001,"rightArmColorId":1001,"leftArmColorId":1001,"rightLegColorId":1001,"leftLegColorId":1001},"assets":[],"defaultShirtApplied":false,"defaultPantsApplied":false,"emotes":[{"assetId":3576686446,"assetName":"Hello","position":1},{"assetId":3360686498,"assetName":"Stadium","position":2},{"assetId":3576823880,"assetName":"Point2","position":3},{"assetId":3576968026,"assetName":"Shrug","position":4}]}');
}

// GET /v2/avatar/users/<userId>/outfits
if (preg_match('/^\/v2\/avatar\/users\/(\d+)\/outfits$/', $uri, $matches)) {
    http_response_code(200);
    die('{"filteredCount":0,"data":[],"total":0}');
}

http_response_code(404);
die('{"errors":[{"code":0,"message":"Not found"}]}');
