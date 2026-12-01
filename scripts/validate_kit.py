#!/usr/bin/env python3
"""Small dependency-free structural validation; NOT a substitute for app tests."""
from pathlib import Path
import sys
root = Path(__file__).resolve().parent.parent
errors=[]
required=['CLAUDE.md','AGENTS.md','COMECE-AQUI.md','PROMPT-INICIAL-CLAUDE.md','backlog/data.json','backlog/index.html','docs/00-visao-produto.md','docs/32-configuracao-github-real.md']
for name in required:
    if not (root/name).is_file(): errors.append('missing: '+name)
for kind in ('agents','skills'):
    base=root/'.claude'/kind
    if not base.is_dir(): errors.append('missing directory: '+str(base))
    else:
        fs=sorted(base.rglob('SKILL.md') if kind=='skills' else base.glob('*.md'))
        if not fs: errors.append('no files in: '+str(base))
        for p in fs:
            text=p.read_text(encoding='utf-8')
            if not text.startswith('---\n') or '\n---\n' not in text[4:]: errors.append('invalid frontmatter: '+str(p.relative_to(root)))
            if 'description:' not in text.split('---',2)[1]: errors.append('missing description: '+str(p.relative_to(root)))
print('Kit validation:', 'PASS' if not errors else 'FAIL')
print('Agents:',len(list((root/'.claude/agents').glob('*.md'))),'Skills:',len(list((root/'.claude/skills').glob('*/SKILL.md'))))
for e in errors: print('ERROR:',e)
sys.exit(bool(errors))
