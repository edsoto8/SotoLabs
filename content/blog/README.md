# Blog content

Each post lives in its own folder: `posts/<YYYY-MM-DD-slug>/index.md`, with any images next to it.
Only `posts/` is published, and drafts (`draft: true`) are left out of the site.

Create a post with:

```bash
dotnet run --project tools/SotoLabs.BlogBuilder -- new "Post title"
```

See [docs/blog/README.md](../../docs/blog/README.md) for the full publishing guide.
