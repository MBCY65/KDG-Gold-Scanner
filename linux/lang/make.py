# Словари: файлы версии для Windows + фразы, которые есть только в Linux (linux.txt) -> res/lang.XX.gz
import gzip,glob,os,re
h=os.path.dirname(os.path.abspath(__file__)); own={}
for bl in open(h+'/linux.txt',encoding='utf-8').read().split('\n\n'):
    l=[x for x in bl.split('\n') if x and not x.startswith('#')]
    if not l: continue
    for x in l[1:]: c,v=x.split('=',1); own.setdefault(c,[]).append((l[0],v))
    assert len(l)==14,(len(l),l[0])
w=[x for x in (h+'/../../windows',h+'/../../KDG_Gold_Scanner_1.29_в_работе') if os.path.isdir(x)][0]
os.makedirs(h+'/../res',exist_ok=True)
for n in ('oui','library'): open(h+'/../res/%s.gz'%n,'wb').write(gzip.compress(open(w+'/src/%s.txt'%n,'rb').read(),9,mtime=0))
ph=lambda s:sorted(set(re.findall(r'\{[#%]?(\d)',s)))
for f in glob.glob(w+'/lang/lang.??.txt'):
    c=os.path.basename(f)[5:7]; t=open(f,encoding='utf-8').read().rstrip('\n')
    have=dict(p.split('\n')[-2:] for p in t.split('\n\n') if len([x for x in p.split('\n') if not x.startswith('#')])==2)
    add=own[c]+[(k[1:],re.sub(r'\(&.\)','',v).replace('&','')) for k,v in have.items() if k.startswith('&') and k[1:] not in have]      # в Linux меню без подчёркнутых букв
    for k,v in add: assert ph(k)==ph(v) and not re.search('[а-яё]',v),(c,k)
    open(h+'/../res/lang.%s.gz'%c,'wb').write(gzip.compress((t+''.join('\n\n%s\n%s'%p for p in add)+'\n').encode(),9,mtime=0))
print('словари готовы:',len(own))
