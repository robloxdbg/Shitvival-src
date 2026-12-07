<?php
header('Content-Type: application/json');

$uri = strtok($_SERVER['REQUEST_URI'], '?');

// GET /v1/locales/user-localization-locus-supported-locales
if ($uri === '/v1/locales/user-localization-locus-supported-locales') {
    http_response_code(200);
    die('{"signupAndLogin":{"id":1,"locale":"en_us","name":"English (United States)","nativeName":"English (United States)","language":{"id":41,"name":"English","nativeName":"English","languageCode":"en","isRightToLeft":false}},"generalExperience":{"id":1,"locale":"en_us","name":"English (United States)","nativeName":"English (United States)","language":{"id":41,"name":"English","nativeName":"English","languageCode":"en","isRightToLeft":false}},"ugc":{"id":1,"locale":"en_us","name":"English (United States)","nativeName":"English (United States)","language":{"id":41,"name":"English","nativeName":"English","languageCode":"en","isRightToLeft":false}},"showRobloxTranslations":false}');
}

http_response_code(404);
die('{"errors":[{"code":0,"message":"Not found"}]}');
