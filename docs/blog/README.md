# SotoLabs blog: publishing guide

The blog at `/blog` is generated from Markdown files in this repository. There is no CMS or database.
Each post is one Markdown file with YAML front matter. The normal .NET build turns the posts into the
files the site reads, so adding a post never needs a change to C# code, the navigation or an index.

## Where things live

| Path | What it is |
| --- | --- |
| `content/blog/posts/<folder>/index.md` | One post per folder. Only this folder is published. |
| `content/blog/posts/<folder>/*.png` (etc.) | The post's images and files. They are published only with the post. |
| `docs/blog/templates/weekly-note.md` | The weekly post template (not published). |
| `tools/SotoLabs.BlogBuilder/` | The generator, plus the `new` and `check` commands. Markdown rendering is configured in `BlogMarkdown.cs`. |
| `src/SotoLabs/Blog/` | The `/blog` and `/blog/{slug}` pages. |
| `src/SotoLabs/wwwroot/blog-data/` | Generated on every build. Gitignored; never edit it. |

Name each folder `YYYY-MM-DD-slug`. The `new` command does this for you, and it keeps the folders in date
order. The folder name itself never appears in a URL.

## Front matter

```yaml
---
title: "What I learned building a CSV Explorer in Blazor"
slug: "building-a-csv-explorer-in-blazor"
date: "2026-12-17"
summary: "Notes on parsing pasted CSV, filtering rows, and keeping the UI responsive."
tags: ["Blazor", ".NET", "SotoLabs"]
draft: true
---
```

| Key | Required | Rules |
| --- | --- | --- |
| `title` | yes | Any text. You can change it at any time; the URL does not depend on it. |
| `slug` | yes | The permanent URL: `/blog/<slug>`. Lowercase letters, digits and single hyphens, at most 80 characters. Must be unique across all posts, **drafts included**. |
| `date` | yes | `YYYY-MM-DD`, and a real calendar date. The listing is sorted by date, newest first; posts with the same date are sorted by slug. |
| `summary` | yes | One or two sentences, shown in the listing and used as the page's meta description. |
| `tags` | no | A list: `["Blazor", ".NET"]` or one `- tag` per line. Each tag must be spelled the same way in every post (`Blazor`, not `blazor` in one place and `Blazor` in another). |
| `draft` | no | `true` or `false` (default `false`). Drafts are only built in a local preview. |
| `updated` | no | `YYYY-MM-DD`. Shown as "Updated …" next to the date. Must not be earlier than `date`. |

These are the changes from the starting format:

- Each post is `posts/<folder>/index.md` rather than a single loose file. That keeps a post's images with
  it, so a draft's images can never be published by mistake.
- `updated` is a new optional key, for revising a post later.
- Unknown keys are errors. For example, `drafts: true` fails the build instead of quietly publishing the
  post.
- A published post (`draft: false`) cannot keep the template's `TODO` text at the start of its title or
  summary.
- The post's title is the page's `<h1>`, so start body headings at `##`. A `#` heading in the body is
  rendered as `<h2>`.

## Create a post

From the repository root:

```bash
dotnet run --project tools/SotoLabs.BlogBuilder -- new "Week 52: Notes on AI coding agents" --tags "AI agents, .NET"
```

This creates `content/blog/posts/<today>-week-52-notes-on-ai-coding-agents/index.md` from the weekly
template, with `draft: true`. Optional flags:

- `--slug my-slug` overrides the slug made from the title.
- `--date 2026-12-24` sets a different date.
- `--tags "A, B"` sets the tags.

Then write the post. Replace the `TODO` summary. Keep, rewrite or delete any of the three sections (*What I
learned*, *What I tried*, *What I'm exploring next*). A few paragraphs, a code walkthrough or a list of
links all work.

To do this without the command, copy `docs/blog/templates/weekly-note.md` to
`content/blog/posts/<date>-<slug>/index.md` and fill in the `{{…}}` placeholders yourself.

## Write

Supported Markdown:

- headings, paragraphs, **bold**, *italic*, ~~strikethrough~~, `inline code`
- bulleted, numbered and task lists
- blockquotes
- pipe tables
- fenced code blocks with a language (` ```csharp `). Long lines scroll inside the block.
- links and bare URLs
- images

Raw HTML is disabled: tags you type are shown as text.

**Links**

| You want | Write | Notes |
| --- | --- | --- |
| A web page | `[text](https://example.com)` | `http`, `https` and `mailto` only. `javascript:`, `data:` and other schemes fail the build. |
| Another post | `[text](/blog/other-slug)` or `[text](../2026-12-10-other/index.md)` | The build fails if that post doesn't exist, or is still a draft. |
| A site page | `[text](/calculator)` | Root-relative paths are rewritten to work under `/SotoLabs/`. |
| A section of this post | `[text](#heading-id)` | Heading ids are the lowercased heading text with hyphens, as on GitHub. |

**Images**

1. Put the file in the post's folder, for example
   `content/blog/posts/2026-12-17-my-post/diagram.png`. Subfolders such as `images/` also work.
2. Reference it by its relative path, with alt text that describes it:
   `![Diagram of the parse pipeline](diagram.png)`.

Missing images and empty alt text fail the build. Remote images (`https://…`) also work. Every file in
the post folder except `index.md` and hidden files is published at
`blog-data/assets/<slug>/…` together with the post, and only with the post.

## Preview a draft locally

```bash
dotnet run --project src/SotoLabs -p:BlogIncludeDrafts=true
```

Open <http://localhost:5297/blog>. Drafts are listed with a **Draft** badge. After you edit a post, stop the
server (Ctrl+C) and run the command again: every build regenerates the blog. Without
`-p:BlogIncludeDrafts=true`, you see exactly what will be published.

`dotnet publish` refuses `BlogIncludeDrafts=true` (error BLOG100), so a preview build can't be deployed.

To check every post, drafts included, without starting the site:

```bash
dotnet run --project tools/SotoLabs.BlogBuilder -- check
```

## Publish

1. Set `draft: false` in the post's front matter, and make sure the summary is written.
2. Check it: run `dotnet run --project tools/SotoLabs.BlogBuilder -- check`, then preview with
   `dotnet run --project src/SotoLabs` (no drafts flag).
3. Verify the release build (see below), if you like.
4. Commit the post folder and open a pull request into `main`. CI builds and tests it. A post error fails
   the build, and the error names the file and line.
5. Merge. The deploy workflow publishes the site.

### Verify a release build under the GitHub Pages base path

```bash
# one-time setup
npm ci --prefix tests/e2e
npx --prefix tests/e2e playwright install chromium

# publishes Release exactly like the deploy workflow (base href /SotoLabs/, 404.html), then runs the blog browser tests
scripts/e2e.sh tests/e2e/blog.test.js

# serve that build to click around: http://127.0.0.1:5300/SotoLabs/blog
node tests/e2e/server.js artifacts/e2e-publish/wwwroot
```

`scripts/e2e.sh` is a bash script; on Windows, run it from Git Bash or WSL.

### How a merge reaches GitHub Pages

`.github/workflows/deploy-pages.yml` runs on every push to `main`:

1. `dotnet test` builds the solution. Building the app runs the blog builder, so a malformed post, a
   duplicate slug, a broken image or an unsafe link stops the deployment here. The tests also validate
   every post in the repository, drafts included.
2. `dotnet publish -c Release` regenerates `wwwroot/blog-data` **without drafts** and publishes it with
   the app.
3. The workflow sets `<base href="/SotoLabs/">`, copies `index.html` to `404.html` (so `/blog/<slug>`
   works when opened directly or refreshed) and uploads the site to GitHub Pages.

GitHub Pages caches files for up to 10 minutes, so a new post can take a few minutes to appear for
someone who already had the blog open.

## Update an existing post

- **Text, title, summary, tags, images:** edit freely. The URL comes from `slug`, so links keep working.
- **Slug:** don't change it. It is the post's permanent URL, and the site has no redirects, so old links
  would break.
- **Date:** keep the original date, because it sets the post's place in the listing. Add or change
  `updated: "YYYY-MM-DD"` for significant revisions.
- **Folder name:** it isn't part of the URL, but keep it stable so history stays easy to follow.
- **Unpublish:** set `draft: true` (or delete the folder). The next deployment removes the post and its
  images.

## Build errors

Errors look like `content/blog/posts/<folder>/index.md(line,col): error BLOGnnn: message`.

| Code | Meaning |
| --- | --- |
| BLOG001 | Front matter missing or not closed with `---` |
| BLOG002 | Front matter is not valid YAML, or not `key: value` pairs |
| BLOG003 | Unknown front matter key (typo protection) |
| BLOG004 | Required field missing or empty |
| BLOG005 | Wrong value type (for example `draft: maybe`) |
| BLOG006 | Invalid slug |
| BLOG007 | Invalid date, or `updated` before `date` |
| BLOG008 | Duplicate slug (names both files) |
| BLOG009 | Tag problems: not a list, empty, repeated, too long or spelled two ways |
| BLOG010 | Unsafe or unsupported URL scheme, or a protocol-relative URL |
| BLOG011 | Missing image or file, or a link to an unknown or draft post |
| BLOG012 | Image without alt text |
| BLOG013 | Published post still has the template's `TODO` title or summary |
| BLOG014 | Layout: a loose `.md` file, or a post folder without `index.md` |
| BLOG015 | Warning: the post is dated in the future |
| BLOG016 | The output folder could not be written |
| BLOG100 | `dotnet publish` with `BlogIncludeDrafts=true` |

Front matter of **every** post, drafts included, is checked on every build. The body of a draft (links and
images) is checked only in preview builds and by `check`, so a half-written draft doesn't block other
changes from deploying.

## Known limitations (v1)

- No dark mode. The shared site layout has no dark theme (Notepad, File Explorer and Projects have their
  own), so the blog follows the light site theme.
- No syntax highlighting. Code blocks are plain and carry a `language-…` class, ready for a highlighter
  later.
- No RSS feed, search, pagination or slug redirects.
- Reading time is an estimate at 200 words per minute.
