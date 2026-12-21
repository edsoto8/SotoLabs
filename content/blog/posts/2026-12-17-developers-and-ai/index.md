---
title: "Developers and AI: why you need it, where it hurts, and what happens if you skip it"
slug: "developers-and-ai"
date: "2026-12-17"
summary: "AI coding tools are now part of the job. Here's why they matter, where they cause real damage, and what happens to developers who sit them out."
tags: ["AI", "Software development", "Career"]
draft: false
---

AI coding assistants went from novelty to default in a very short time. Many developers now use one
every day: in the editor, in the terminal, or as an agent that opens pull requests on its own. That makes this a good moment to be honest about it. AI is useful, it carries real risks, and
ignoring it is turning into a choice with consequences.

## Why developers need it

**It removes the boring parts.** Boilerplate, test scaffolding, mapping one object to another,
writing the fifth CRUD endpoint of the week. None of that is where a developer adds value, and an
assistant can draft it in seconds.

**It shortens the path into unfamiliar code.** Asking "what does this module do, and where is the
retry logic?" gets you oriented in a new codebase much faster than reading it file by file. The same
goes for a new language, framework or API.

**It's a patient pair programmer.** You can think out loud, ask the same question three ways, and get
a second opinion on a design at 11 p.m. without bothering anyone.

**It makes trying ideas cheap.** When a prototype costs an hour instead of a day, you try more of
them, and the bad ones get thrown away sooner.

## Why it can be bad

**It's confidently wrong.** Generated code usually *looks* right. It compiles, it reads well, and it
can still be wrong in ways that are easy to miss in review. Here's the kind of thing that slips
through:

```csharp
// Looks fine. It's a SQL injection.
var sql = $"SELECT * FROM Users WHERE Email = '{email}'";
var user = await connection.QuerySingleOrDefaultAsync<User>(sql);

// What it should be: a parameterized query.
var user = await connection.QuerySingleOrDefaultAsync<User>(
    "SELECT * FROM Users WHERE Email = @email", new { email });
```

**Skills fade if you never use them.** If the tool always writes the loop, the query and the
regular expression, you stop practising them. That's fine until the day you have to debug what it
wrote, and debugging needs exactly those skills.

**Security and privacy.** Pasting production data, secrets or proprietary code into a tool without
knowing where it goes is a real risk. So is accepting a dependency the model suggested without
checking that the package exists and is the one you think it is.

**Volume over quality.** It's easy to produce far more code than anyone can review properly. More
code means more to maintain, more surface for bugs, and pull requests that reviewers skim instead of
reading.

> The tool writes the code. You still own it: in review, in production, and at 2 a.m. when it breaks.

## What happens if you don't use it

Skipping AI entirely is starting to look like refusing to use an IDE or a search engine. Nobody
will stop you, but:

- **You'll be slower on routine work** than the people next to you, and that gap shows up in
  estimates, reviews and hiring loops.
- **You'll miss how the job is changing.** More of a developer's time is going into specifying,
  reviewing and directing work rather than typing it. That's a skill, and you only build it by doing
  it.
- **You won't be able to judge it.** The developers who can say "this suggestion is wrong, and
  here's why" are the ones who've used these tools enough to know their failure modes.

Not using AI won't end a career overnight. But staying out of it entirely means falling behind, a
little at a time.

## Where I land

Use it, and stay in charge:

1. **Let it draft, but review everything** as if a new teammate wrote it.
2. **Keep writing the hard parts yourself** sometimes, so the skills stay sharp.
3. **Never paste secrets or private data** into a tool you haven't vetted.
4. **Make tests the referee.** If the AI wrote it, a test should prove it works.
5. **Stay curious about the tools.** They change every few months, and so do their strengths and
   blind spots.

AI won't replace developers who understand what they're building. It will make them faster, and it
will make the gap between them and everyone else wider.
