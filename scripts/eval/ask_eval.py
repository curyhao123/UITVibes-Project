# Usage: ask_eval.py <eval-labeled.json> <search-service>/api/search/ask <out.json>
import json,sys,re,time,urllib.request,collections
ev=json.load(open(sys.argv[1])); url=sys.argv[2]; out=sys.argv[3]
qs=[q for q in ev['queries'] if q['expectedTargetIds']]
by=collections.defaultdict(list)
for q in qs: by[q['category']].append(q)
pick=[]; i=0
while len(pick)<30:
  for c in sorted(by):
    if i<len(by[c]) and len(pick)<30: pick.append(by[c][i])
  i+=1
res=[]
for q in pick:
  req=urllib.request.Request(url,data=json.dumps({"question":q['query']}).encode(),headers={"Content-Type":"application/json","X-User-Id":ev['viewerId']})
  t=time.time(); body=urllib.request.urlopen(req,timeout=180).read().decode(); dt=time.time()-t
  ev_=[]; cur=None
  for line in body.split('\n'):
    if line.startswith('event: '): cur=line[7:]
    elif line.startswith('data: '): ev_.append((cur,json.loads(line[6:])))
  meta=next((d for e,d in ev_ if e=='meta'),{}); ans=''.join(d['text'] for e,d in ev_ if e=='delta')
  cits={c['index']:c['targetId'] for c in meta.get('citations',[])}
  used=[int(n) for n in re.findall(r'\[(\d+)\]',ans)]
  ctext={c['index']:c['content'] for c in meta.get('citations',[])}
  nums=re.findall(r'\d[\d.,:/–-]*\d|\d',re.sub(r'\[\d+\]','',ans))
  src=' '.join(ctext.get(n,'') for n in set(used))
  unsupported=[x for x in nums if x not in src]
  res.append(dict(query=q['query'],category=q['category'],found=meta.get('found'),isFallback=meta.get('isFallback'),answer=ans,
    citations=cits,used=used,invalid=[n for n in used if n not in cits],
    citedRelevant=any(cits.get(n) in q['expectedTargetIds'] for n in used),
    retrievedRelevant=any(t in q['expectedTargetIds'] for t in cits.values()),latency=round(dt,2),nums=nums,unsupported=unsupported))
  print('.',end='',flush=True)
json.dump(res,open(out,'w'),ensure_ascii=False,indent=1)
n=len(res); f=sum(r['found'] for r in res)
print('\nnumbers',sum(len(r['nums']) for r in res),'unsupported',sum(len(r['unsupported']) for r in res),'answersAllSupported',sum(1 for r in res if r['found'] and not r['unsupported']))
print('\nn',n,'found',f,'withCitation',sum(bool(r['used']) for r in res),'invalidCitations',sum(len(r['invalid']) for r in res),
 'answersWithInvalid',sum(bool(r['invalid']) for r in res),'citedRelevant',sum(r['citedRelevant'] for r in res),'retrievedRelevant',sum(r['retrievedRelevant'] for r in res),
 'fallback',sum(bool(r['isFallback']) for r in res))
lat=sorted(r['latency'] for r in res); print('latency mean',round(sum(lat)/n,2),'p50',lat[n//2],'max',lat[-1])
