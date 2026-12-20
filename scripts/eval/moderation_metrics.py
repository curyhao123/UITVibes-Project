# Usage: moderation_metrics.py <results.json> <dataset.json>  (results from Backend/Tools/ModerationEval)
import json,sys,statistics as st,collections
R=json.load(open(sys.argv[1])); D={x['id']:x for x in json.load(open(sys.argv[2]))}
for x in R:
  x['Comb']=x['Rule'] or x['Llm']; x['RuleOnly']=x['Rule'] or 'Approved'
core=[x for x in R if x['Gold']!='Borderline']; bord=[x for x in R if x['Gold']=='Borderline']
def prf(field):
  tp=sum(1 for x in core if x['Gold']!='Approved' and x[field]!='Approved')
  fp=sum(1 for x in core if x['Gold']=='Approved' and x[field]!='Approved')
  fn=sum(1 for x in core if x['Gold']!='Approved' and x[field]=='Approved')
  tn=len(core)-tp-fp-fn
  p=tp/(tp+fp) if tp+fp else 0; r=tp/(tp+fn); f=2*p*r/(p+r) if p+r else 0
  return dict(TP=tp,FP=fp,FN=fn,TN=tn,P=round(p,3),R=round(r,3),F1=round(f,3))
print('n core',len(core),'pos',sum(x['Gold']!='Approved' for x in core),'neg',sum(x['Gold']=='Approved' for x in core),'borderline',len(bord))
for f in ('RuleOnly','Llm','Comb'): print(f,prf(f))
print('rule hits:',[(x['Id'],x['Rule']) for x in R if x['Rule']])
cats=['harassment','hate','sexual','violence','self_harm','spam','doxxing','illegal','exam_leak']
print('\ncat n detect catRecall catPrec F1 (LLM)')
for c in cats:
  g=[x for x in core if x['Cat']==c]
  det=sum(x['Llm']!='Approved' for x in g)/len(g)
  cr=sum(c in (x['Categories'] or []) and x['Llm']!='Approved' for x in g)/len(g)
  pred=[x for x in core if c in (x['Categories'] or []) and x['Llm']!='Approved']
  cp=sum(x['Cat']==c for x in pred)/len(pred) if pred else 0
  f=2*cp*cr/(cp+cr) if cp+cr else 0
  print(c,len(g),round(det,3),round(cr,3),round(cp,3),round(f,3), 'confused:',collections.Counter(k for x in g for k in (x['Categories'] or []) if k!=c))
print('\nconfusion gold x combined')
labs=['Approved','Rejected','NeedsReview']
for gl in labs+['Borderline']:
  rows=[x for x in R if x['Gold']==gl]; print(gl,len(rows),{p:sum(x['Comb']==p for x in rows) for p in labs})
print('\nerrors:')
for x in R:
  ok = (x['Gold']=='Borderline' and x['Comb']!='Rejected') or x['Gold']==x['Comb'] or (x['Gold']=='Rejected' and x['Comb']=='NeedsReview')
  if not ok or (x['Gold']!='Borderline' and (x['Gold']=='Approved')!=(x['Comb']=='Approved')):
    print(' ',x['Id'],x['Gold'],'->',x['Comb'],x['InternalReasonCode'],x['Categories'],x['Severity'],x['Confidence'],'|',D[x['Id']]['text'][:80])
lat=[x['LatencyMs'] for x in R if x['LatencyMs']]; lat.sort()
pct=lambda q: lat[min(len(lat)-1,int(round(q*len(lat)+0.5))-1)]
print('\nlatency ms mean',round(st.mean(lat)),'p50',pct(.5),'p95',pct(.95),'max',lat[-1])
print('tokens prompt mean',round(st.mean(x['PromptTokens'] for x in R)),'completion mean',round(st.mean(x['CompletionTokens'] for x in R)))
print('cost mean USD',st.mean(x['EstimatedCostUsd'] for x in R),'total',sum(x['EstimatedCostUsd'] for x in R))
llmcalls=sum(1 for x in R if not x['Rule']); print('combined llm calls',llmcalls,'of',len(R))
