# Reforge Pity Tracker - Agent Guide

Guidelines for working on the **Reforge Pity Tracker** (`apps/reforge`), one of five apps in this monorepo (the others are `apps/boss-guide`, `apps/speedrun`, `apps/pvp` and `apps/2t`). Read this before changing anything here. The full spec is [docs/reforge-app.md](../../docs/reforge-app.md); the game mechanics reference is [docs/reforge.md](../../docs/reforge.md).

## What this app is (and is not)

- A **milestone-based, pure pity tracker** for Where Winds Meet weapon reforge. The player records a milestone when a node turns gold, is locked/unlocked, or is reverted - NOT every roll.
- A client-side SPA: Vite + React 18 + TypeScript + Tailwind 4. **No backend, no router, no CMS.** State lives in `localStorage`.
- It is intentionally **not** a roll simulator, RNG predictor, or strategy advisor, and it does **not** track gold variant/set or target looks. Do not reintroduce these - prior iterations deliberately removed them.

## The one mental model that matters

The single source of truth is an ordered `MilestoneInput[]` **per session**. The entire per-node table is **derived** by `replay(inputs)` in [src/lib/engine.ts](src/lib/engine.ts). Only the inputs are persisted (the app keeps many named sessions plus the active id - see `storage.ts`); never store computed state (pity, stones, snapshots).

```
MilestoneInput[]  --replay()-->  Milestone[] (snapshots + running totals)  -->  table
```

Consequences: editing/deleting a milestone is just a list mutation + re-replay; the "current state" is the last milestone's snapshot (or `createInitialNodes()` when empty).

## Architecture

- `src/types/reforge.ts` - domain types. `goldHits` is `NodeId[]` (no variant); the `unlock` milestone enables a node; `Session` wraps a named `MilestoneInput[]`; `PersistedState` is v4 (`sessions` + `activeSessionId`).
- `src/lib/constants.ts` - all game numbers. Change tuning here, never inline. `LEGACY_UNLOCK_ROLLS` is migration-only (the real unlock totals vary per weapon, so unlocking is now a manual milestone); `INITIALLY_ENABLED_NODE_IDS` is just Node 1.
- `src/lib/id.ts` - shared `uid()` (`crypto.randomUUID`) for session/milestone ids; used by storage and the hook.
- `src/lib/engine.ts` - **pure, framework-free** logic. Put business logic here, not in components. (Session-agnostic: it replays one `MilestoneInput[]` and is unaffected by multi-session.)
- `src/lib/migrate.ts` - **pure** `synthesizeUnlocks`: inserts `unlock` milestones into pre-manual-unlock inputs (v1/v2/v3 data and legacy export files) by splitting roll batches at the legacy thresholds. Used by `storage.ts` and `sessionIo.ts`.
- `src/lib/storage.ts` - localStorage load/save, version-gated (v4), with in-memory fallback. Pure exported `coerceState` migrates v2 and v3 (synthesizing unlocks) and repairs/validates v4.
- `src/lib/sessionIo.ts` - **pure** session JSON export/import: `serializeSession`, `parseSessionExport` (validates the file envelope), and strict `sanitizeMilestoneInputs`. The DOM glue (download/file-read) lives in `SessionBar`, not here.
- `src/hooks/useReforgeSession.ts` - `useReducer` over `{ sessions, activeSessionId }`; milestone actions target the active session, session actions create/switch/rename/delete/import; derives `replay` via `useMemo`; persists.
- `src/components/` - `SessionBar`, `CurrentStateBar`, `MilestoneTable`, `RollMilestoneForm`, `RevertMilestoneForm`, plus the two rails: `Legend` (static key for the table cues) and `GoldStats` (gold-luck pity distribution; renders the pure `goldPityDistribution`). `App` lays these out as three columns (legend left, tracker center, stats right) that stack on mobile.

## Invariants that are easy to get wrong

- **Unlocks are manual milestones**: a node is enabled only by an `unlock` milestone (not by roll count - the totals vary per weapon). `applyUnlock` sets pity to 1 (the unlock roll is the first pity) and is idempotent; Misc (Node 5) turns gold with pity 0 instead. Because the first pity comes from the unlock, roll accrual is just `node.locked || !node.enabled ? 0 : rolls` (no threshold clamp). The UI gates unlocking to the next node in sequence (`nextUnlockableNodeId`); the engine itself stays order-permissive.
- **Locks are their own milestones**, so lock config is constant within a roll segment - that is why cost (`rolls * cost(lockedCount)`) and pity accrual are simple. Keep lock (and unlock) changes as separate milestones.
- **`enabled` is folding state**: it propagates through snapshots (set by `applyUnlock`, never re-derived from roll count). Preserve it via the `...node` spread in `applyRoll`/`applyRevert`; only an enabled node can accrue pity or be a gold hit.
- **Re-rolling an UNLOCKED gold clears its gold** (gambled away); a **LOCKED** gold is frozen and keeps its star. See the `accruing > 0` branch in `applyRoll`.
- **Node 5** turns gold when unlocked: never rolled, never locked, not counted in cost, no pity. Always special-case it (it never appears in `goldPity`, so it is naturally excluded from the gold-luck stats).
- **`goldPity`** records pity-at-gold per node for the gold-luck cell color, because the snapshot pity is 0 after a gold. Keep it derived in replay.
- **Revert** zeroes all pity but keeps `enabled` (permanent unlocks), `cumulativeRolls`, and `cumulativeStones` (no stone refund).
- **Only the latest milestone** can be edited or deleted.
- **Cell highlighting**: gold-luck colors (`GOLD_LUCK` 30/50 thresholds) show on the row a node golded; the "about to pop" pulse (`isSoon`, `SOON_PITY`) shows on the **latest row only** and on the current-state chips, and honors `prefers-reduced-motion`.

## Adding or changing behavior

1. Implement logic in `engine.ts` as a pure function; wire UI through `useReforgeSession`.
2. Add/extend Vitest tests in `src/lib/engine.test.ts` (this repo expects tests for logic you write). Cover boundaries (unlock crossings, locks, gold/re-roll, revert, Node 5).
3. Keep detailed top-level and inline comments explaining the *why* (a repo-wide rule).
4. **Update [docs/reforge-app.md](../../docs/reforge-app.md)** whenever behavior, data model, or UI changes.
5. If you change the persisted schema, bump/guard `version` in `storage.ts` and add a migration in the pure `coerceState` (see the v2/v3 paths, `normalizeInputs`, and `synthesizeUnlocks`) so existing sessions are not silently corrupted. Keep `coerceState` pure and covered by `storage.test.ts`. Mirror file-format changes in `sessionIo.ts` (`EXPORT_VERSION`) and migrate older `exportVersion`s on import.

## Commands (run from repo root)

- Dev: `pnpm dev:reforge` (http://localhost:2120)
- Build + typecheck: `pnpm --filter wwm-reforge build` (`tsc --noEmit && vite build`)
- Tests: `pnpm --filter wwm-reforge test` (Vitest)
- Lint/format: `pnpm lint` (Biome, workspace-wide). Always finish with build + test + lint green.

## Conventions

- Imports use the `@/` alias to `src/`. Biome formats with single quotes and moves imports above top-of-file comments - that reordering is expected, do not fight it.
- Theme: reuse the wuxia tokens in [src/index.css](src/index.css) (`bg`, `surface`, `gold`, tier colors). Mobile-first.
- TypeScript is strict with `noUnusedLocals`/`noUnusedParameters`; keep imports and params clean.

## Deployment

This app deploys to **Vercel** (Root Directory `apps/reforge`, Vite preset, output `dist/`), with `base: '/'`. The Node version comes from the **root** `package.json` `engines.node` (currently `24.x`; mirrored in `apps/reforge/package.json`; `.nvmrc` is ignored by Vercel). The boss guide - not this app - is the one on GitHub Pages; do not couple the two.
