#!/bin/bash
# Takes the pictures or the shots for the films on GitHub's Windows machine, from the branch that is checked out (push first).
# Usage: tools/shots.sh <pictures|films> <new folder outside the repository>
R=repos/PrajwalShingadi/Engineering_Project_FileExplorer; B=$(git branch --show-current); K=$1; D=$2; mkdir -p $D
T=$(date -u +%Y-%m-%dT%H:%M:%SZ)
gh api -X POST $R/actions/workflows/windows-build.yml/dispatches -f ref=$B -F "inputs[$K]=true" || exit 1
ID=; for i in $(seq 1 20); do sleep 3; for c in $(gh api "$R/actions/workflows/windows-build.yml/runs?branch=$B&event=workflow_dispatch&created=%3E%3D$T&per_page=5" --jq '.workflow_runs[].id'); do n=$(gh api $R/actions/runs/$c/jobs --jq '[.jobs[]|select(.name=="pictures")|.steps[]?.name]|join(",")'); [ -n "$(cat $D/../taken 2>/dev/null | grep $c)" ] || ID=$c; done; [ -n "$ID" ] && break; done
echo $ID >> $D/../taken; echo run $ID
for i in $(seq 1 150); do s=$(gh api $R/actions/runs/$ID --jq '.status + " " + (.conclusion // "-")' 2>/dev/null); case "$s" in completed*) break;; esac; sleep 5; done; echo "$s"
J=$(gh api $R/actions/runs/$ID/jobs --jq '.jobs[] | select(.name=="pictures") | .id'); gh api $R/actions/jobs/$J/logs > $D/run.log; ls -la $D/run.log
python3 -I - $D <<'PY'
import re,base64,sys
D=sys.argv[1]+'/'; name=None; buf=[]; marks=[]; n=0; size=0
for raw in open(D+'run.log',encoding='utf-8',errors='replace'):
    line=re.sub(r'^\ufeff?\d{4}-\d\d-\d\dT[\d:.]+Z ?','',raw).strip()
    if line.startswith('SCREEN-BEGIN ') and line.endswith('.png'): name=re.sub(r'[^\w .,-]','_',line[13:]);buf=[]
    elif line=='SCREEN-END' and name:
        b=base64.b64decode(''.join(buf)); open(D+name,'wb').write(b); n+=1; size+=len(b); name=None
    elif name: buf.append(line)
    elif line.startswith(('SHOT ','MARK ')): marks.append(line)
    elif 'saved  ' in line or 'PROBLEM' in line or 'error' in line.lower(): print(line[:300])
open(D+'marks.txt','w',encoding='utf-8').write('\n'.join(marks)); print(n,'pictures',size//1024,'KB',len(marks),'marks')
PY
