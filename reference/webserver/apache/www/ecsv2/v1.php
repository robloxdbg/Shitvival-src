<?php
header('Content-Type: application/json');

// /client/pbe and /timespent/pbe — just accept and return empty ok
http_response_code(200);
die('{}');
