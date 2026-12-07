#!/bin/sh

S=$(dirname "$0")
scp -q -o BatchMode=yes "$S/sql.ps1" xbox3@192.168.1.25:'C:/Users/Vancy/rbx/sqlq.ps1' && scp -q -o BatchMode=yes "$1" xbox3@192.168.1.25:'C:/Users/Vancy/rbx/q.sql' && ssh -o BatchMode=yes xbox3@192.168.1.25 'powershell -NoProfile -ExecutionPolicy Bypass -File C:\Users\Vancy\rbx\sqlq.ps1 & del C:\Users\Vancy\rbx\sqlq.ps1 C:\Users\Vancy\rbx\q.sql'
