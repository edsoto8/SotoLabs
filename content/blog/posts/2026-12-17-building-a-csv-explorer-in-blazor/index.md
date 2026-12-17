---
title: "What I learned building a CSV Explorer in Blazor"
slug: "building-a-csv-explorer-in-blazor"
date: "2026-12-17"
summary: "Notes on parsing pasted CSV, filtering rows, and keeping the UI responsive."
tags: ["Blazor", ".NET", "SotoLabs"]
draft: true
---

*This is a sample draft. It shows the weekly note format and is only visible in a local draft
preview: it is never part of the published site. Edit it into a real post, or delete its folder.*

A short intro: what this week was about, in a sentence or two.

## What I learned

- **Pasted CSV is messier than files.** Spreadsheets paste tab-separated text, so the parser
  has to detect the delimiter instead of assuming commas.
- **Quoted fields can span lines**, which means splitting on newlines first is a bug.
- Keeping parsing off the UI thread matters more than making the parser itself faster.

> Measure before optimizing: the slow part was rendering rows, not parsing them.

## What I tried

The first version filtered rows with a straightforward LINQ query:

```csharp
var matches = rows
    .Where(row => row.Cells.Any(cell => cell.Contains(query, StringComparison.OrdinalIgnoreCase)))
    .Take(500)
    .ToList();
```

Placeholder numbers, to show a table (replace with real measurements):

| Approach            | 10k rows | 100k rows |
| ------------------- | -------: | --------: |
| Filter on each key  |    12 ms |    140 ms |
| Debounced filter    |    12 ms |    140 ms |
| Virtualized results |     3 ms |      4 ms |

The pipeline, roughly:

![Diagram: paste or open a file, parse in a worker, then filter and render a virtualized grid](pipeline.svg)

## What I'm exploring next

1. Column type inference (numbers, dates, booleans).
2. Exporting the filtered rows.
3. Reading up on [Blazor virtualization](https://learn.microsoft.com/aspnet/core/blazor/components/virtualization).

See also the [CSV Explorer](/csv-explorer) app on this site.
