# DotRecast.Recast

Recast from [DotRecast](https://github.com/ikpil/DotRecast) 2024.2.3 (tag `2024.2.3`), under its license in
`LICENSE.txt`: the navmesh build step of the field navigation (`src/Ms2.Navigation`). It is built from source here so
that the build can keep its spans in arrays; DotRecast.Core and DotRecast.Detour stay the released packages. The
assembly keeps the release's name and version, so the navmesh caches stay valid while the output is the same.

Changes from the release, which leave the built navmesh byte-equal (the navigation tests compare a saved navmesh with
the release's for a set of fields):

- `RcSpan` is a struct linked by index (`next`, 0 = none). `RcHeightfield` keeps the spans in fixed 64 K chunks with a
  free list (`Span`, `AllocSpan`, `FreeSpan`), and a span merged away in `RcRasterizations.AddSpan` goes back on the
  list (the release dropped it). The release allocated one object per span, millions per field. The heightfield's
  column heads (`spans`) are span indices.
- `RcCompactSpan` is a mutable struct written in place in `RcCompacts.BuildCompactHeightfield` and `RcRegions`;
  `RcCompactSpanBuilder` is gone. `RcRecast.SetCon` takes the span by `ref`.
- `RcRegions.ExpandRegions` takes the dirty-entry list from `BuildRegions`, which hands the same one to every call.
- `RcFilters.FilterLedgeSpans` keeps, per column, a cursor to the first neighbour span of each direction that can still
  overlap one of the column's spans, and stops a neighbour walk once a neighbour's floor reaches the span's ceiling. A
  column of a hundred stacked spans no longer walks its neighbours' hundred spans for each of its own.
- `RcHeightfield` records, per column, the span `RcRasterizations.AddSpan` added last and the span under it (`lastAdded`,
  `belowLastAdded`). `AddSpan` starts its walk there when the new span lies above it, instead of at the column's bottom
  (the column's spans are sorted and apart, so no span under it can merge with the new one). With the triangles fed
  bottom up (`NavMeshBuilder` sorts them), a tall stack of spans is no longer walked from the bottom for each span added.

Files with a change say so in a comment ("Altered from the release"). The heightfield layers (`RcLayers`) are not
used by the field navigation and are left as released, except that two source comments in Korean (`RcLayers`, `RcMeshs`)
are translated to English.

A change that alters the built navmesh must raise `NavConfig.Version`, so the caches already built are built again.
