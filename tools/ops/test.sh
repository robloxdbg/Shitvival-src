#!/bin/sh

S=$(dirname "$0"); (cd /Users/maidar/PROJECTS/ecs/roblox-source && COPYFILE_DISABLE=1 tar --no-xattrs --exclude bin --exclude obj --exclude uploads --exclude cache -cf $S/test-copy.tar server/src server/tests) && scp -q $S/test-copy.tar $S/testrun.ps1 xbox3@192.168.1.25:rbx/ && ssh -o BatchMode=yes xbox3@192.168.1.25 "powershell -NoProfile -ExecutionPolicy Bypass -File C:\\Users\\Vancy\\rbx\\testrun.ps1 \"$1\""
