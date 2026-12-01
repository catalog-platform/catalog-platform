# Nicoleli Glow (segundo tenant)

Loja de maquiagem em Blumenau/SC, pedido por WhatsApp. Mesmo código das empadas: só configuração e tokens.

- `site-config.example.json`: demonstração (`isDemo: true`, `publishable: false`). Dados reais só os dos anúncios da cliente (ver `BRIEFING.md`).
- `BRIEFING.md`: dados, pendências, privacidade e direção visual. `CONTENT-APPROVAL.md`: checklist de aprovação.
- `fotos-originais/`: fotos do próprio cliente (originais). O site usa cópias recortadas/redimensionadas em `apps/storefront/public/fotos/nicoleli/`. A embalagem "ANA 1108" não é usada.
- `referencias/`: anúncios e prints enviados pela cliente (não são fotos de produto para o site).

## Rodar

```bash
npm run build:nicoleli -w apps/storefront   # preview, build em .next-nicoleli
npm run start:nicoleli -w apps/storefront   # http://localhost:3106
npm run dev:nicoleli -w apps/storefront
npx playwright test nicoleli-glow           # em apps/storefront (desktop 1440 + mobile 390, axe)
```

`CATALOG_ENV=production` falha de propósito enquanto houver demo, placeholders ou aprovação pendente.
