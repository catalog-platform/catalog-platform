#!/usr/bin/env python3
"""Validação estrutural do backlog; não consulta PR remoto nem garante que CI passou."""
from pathlib import Path
import json,re,sys,datetime
p=Path(__file__).resolve().parents[1]/'backlog'/'data.json'
try: data=json.loads(p.read_text(encoding='utf-8'))
except Exception as ex: print('ERRO: JSON inválido:',ex);sys.exit(1)
valid={'todo','ready','in_progress','in_review','blocked','done'}
phase_ids={x['id'] for x in data.get('phases',[])}
items=data.get('items',[])
ids=set();errors=[]
for item in items:
    i=item.get('id','')
    if not re.fullmatch(r'F[0-4]-\d{2}',i): errors.append(f'{i}: ID inválido')
    if i in ids: errors.append(f'{i}: duplicado')
    ids.add(i)
for item in items:
    i=item['id']; st=item.get('status')
    if item.get('phase') not in phase_ids: errors.append(f'{i}: fase desconhecida')
    if st not in valid: errors.append(f'{i}: status desconhecido')
    if not item.get('title') or not item.get('acceptance'): errors.append(f'{i}: sem título/aceite')
    for dep in item.get('dependsOn',[]):
        if dep not in ids: errors.append(f'{i}: dependência {dep} ausente')
        if dep==i: errors.append(f'{i}: auto-dependência')
    for fld in ('prUrl','previewUrl'):
        val=item.get(fld)
        if val and not re.fullmatch(r'https://[^\s]+',val): errors.append(f'{i}: {fld} precisa ser HTTPS')
    if st=='blocked' and not item.get('blockedReason'): errors.append(f'{i}: bloqueio sem motivo')
    if st=='done':
        for req in ('commit','prUrl','completedAt','evidence'):
            if not item.get(req): errors.append(f'{i}: done sem {req}')
        if item.get('commit') and not re.fullmatch(r'[0-9a-f]{7,40}',item['commit']): errors.append(f'{i}: SHA inválido')
        try:
            if item.get('completedAt'): datetime.date.fromisoformat(item['completedAt'])
        except ValueError: errors.append(f'{i}: completedAt inválido')
if errors:
    print('Backlog inválido:')
    for e in errors: print(' -',e)
    sys.exit(1)
print(f'OK: {len(items)} cartões, {len(phase_ids)} fases e vínculos válidos. NÃO verifica o merge remoto.')
