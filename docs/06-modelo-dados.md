# 06 — Modelo de dados inicial e invariantes

> Esquema lógico proposto. Campos e migrações definitivas são definidos em PR/ADR, sem criar funcionalidades de F2/F3 durante F1.

| Entidade | Colunas principais | Invariantes |
|---|---|---|
| Tenant | Id, Slug, DisplayName, Status, TimeZone, Currency | slug global único; BRL inicial |
| TenantDomain | Id, TenantId, Hostname, Status, IsPrimary, VerifiedAt | hostname global único; no máximo um primário ativo por tenant |
| TenantBranding | TenantId, ColorsJson, LogoAssetId, HeroAssetId, FontTokensJson | sanitizar tokens; referências de ativos do tenant |
| TenantContent | Id, TenantId, SectionKey, TextJson, Version, PublishedAt | schema versionado; preview antes de publicar |
| AppUser | Id, EmailNormalized, AuthProviderSubject | sem senha em texto plano |
| TenantMembership | TenantId, UserId, Role, Status | composto único; papéis por tenant |
| Category | Id, TenantId, Name, Slug, SortOrder, Status | unique (TenantId, Slug) |
| Product | Id, TenantId, Name, Slug, Description, PriceCents, Status, AvailabilityMode, TrackStock, Version | preço >= 0; unique tenant+slug |
| ProductCategory | TenantId, ProductId, CategoryId | FK consistentes para mesmo tenant |
| ProductVariant | Id, TenantId, ProductId, Name, Sku?, PriceOverrideCents?, Status | opcional em F2, necessário se variantes com estoque |
| ProductAsset | Id, TenantId, ProductId, AssetId, SortOrder, AltText | escopo do tenant |
| Asset | Id, TenantId, ObjectKey, MediaType, SizeBytes, Status | key interna, não URL arbitrária |
| InventoryBalance | Id, TenantId, ProductId, VariantId?, OnHand, Reserved, Version | quantidades inteiras >= 0; disponível = OnHand - Reserved |
| InventoryMovement | Id, TenantId, ProductId, VariantId?, Delta, Reason, ActorUserId, Before, After, AtUtc, IdempotencyKey | somente append; delta != 0; rastreável |
| AuditLog | Id, TenantId, ActorUserId, Action, EntityType, EntityId, AtUtc, MetadataSafe | imutável; não incluir segredo/PII excessiva |
| SlugRedirect | Id, TenantId, EntityType, OldSlug, NewSlug | preservar links públicos |

## Constraints essenciais
- FK de `ProductCategory` deve impedir produto da loja A vincular à categoria da B (preferir chaves compostas com `TenantId`).
- Índices em `TenantId`, `Status`, `Slug`, ordens; `TenantDomain.Hostname` único normalizado.
- Valores monetários como inteiros de centavos ou `decimal(18,2)` no banco, nunca `float`.
- Datas no banco em UTC; timezone da loja para exibição.
- Arquivamento lógico para objetos referenciados; deleção física e política de retenção tratadas separadamente.

## Migração do arquivo fixo ao banco (F1 → F2)
1. Arquivo de origem validado por schema (`tenant_slug`, stable keys, categorias, produtos e imagens).
2. Script de importação determinístico/idempotente (mesma execução não duplica); relatório contagem e checksums.
3. Prévia em staging; teste comparando URLs/preços/imagens antes/depois.
4. Ativar API para tenant com feature flag; manter rollback controlado de versão. Evitar escrita simultânea em duas fontes sem estratégia definida.
5. Após validar, fonte única de verdade é o banco. Arquivo permanece apenas fixture histórica.
