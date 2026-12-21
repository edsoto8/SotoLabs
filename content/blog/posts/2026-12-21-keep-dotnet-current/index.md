---
title: "Keep your .NET current: why falling behind costs more than upgrading"
slug: "keep-dotnet-current"
date: "2026-12-21"
summary: ".NET 8 and .NET 9 are now out of support. Why staying on the latest stable .NET pays off, what drifting behind really costs, and a routine that keeps upgrades small."
tags: [".NET", "Software development", "Maintenance"]
draft: false
---

Last month, on November 10, 2026, .NET 8 and .NET 9 reached end of support on the same day. Any
app still running on them stopped getting security patches. .NET 11 shipped the same month. If
your projects are on .NET 8 or older, or still on .NET Framework, this post makes the case for
moving them forward, and for making sure you never fall that far behind again.

## How .NET support works now

Modern .NET ships one major version every November, and versions alternate between two tracks:

- **Long Term Support (LTS)**, the even numbers (.NET 8, .NET 10): supported for three years.
- **Standard Term Support (STS)**, the odd numbers (.NET 9, .NET 11): supported for two years.

Microsoft treats both tracks as production quality. The only difference is how long support
lasts. On top of that, every supported version gets a servicing update each month with security
and reliability fixes. Only the latest patch counts as supported.

Today that leaves two supported versions:

| Version | Track | Released | Support ends |
|---|---|---|---|
| .NET 11 | STS | November 2026 | November 14, 2028 |
| .NET 10 | LTS | November 2025 | November 14, 2028 |
| .NET 9 | STS | November 2024 | Ended November 10, 2026 |
| .NET 8 | LTS | November 2023 | Ended November 10, 2026 |

Notice that .NET 10 and .NET 11 both run out on the same day. Choosing the newest release no
longer costs you any support time. That removes the old excuse that "STS is too short-lived".

## What falling behind actually costs

**Security first.** Once a version reaches end of support, no more patches arrive. A
vulnerability found next month in the runtime or ASP.NET Core gets fixed in .NET 10 and .NET 11,
and stays open in your .NET 8 app. Security reviews and compliance checks tend to flag an
unsupported runtime even before anyone finds a specific hole in it.

**Your dependencies move on without you.** Library authors follow the supported versions. Over
time, the newest release of a package you depend on drops your target framework. You end up
pinned to an old version of the package too, and miss its bug fixes along with the runtime's.
One stale dependency quietly becomes five.

**Your platform moves on too.** Hosting services, container base images, CI images and IDEs drop
older runtimes on their own schedules. An upgrade you put off can turn into an emergency when a
build agent or hosting plan stops supporting your version.

**The upgrade gets harder the longer you wait.** Going from one version to the next means
reading one set of breaking-change notes. Jumping three versions at once means three sets, all
tangled together, plus every package that changed in the meantime. A routine upgrade that would
have taken an afternoon becomes a project that needs its own plan and budget.

**You fall behind as a developer, too.** New language features, APIs and templates assume a
current SDK. Documentation, samples and answers online move to the current version. Staying on an
old stack means learning the platform as it was, not as it is.

## What upgrading gets you

- **Security fixes**, delivered every month, for as long as the version is supported.
- **Performance work you don't have to write.** Every release brings runtime, JIT, garbage
  collector and library improvements. Often a recompile is enough to get them.
- **Newer C# and better tooling.** New language versions, analyzers and SDK features arrive with
  each release.
- **A shorter next upgrade.** Staying one step behind at most keeps every future move small.

This site is a good example. SotoLabs runs on .NET 10, and its blog is built by a small .NET
tool during every build. Keeping both on a current SDK means the docs, packages and tooling all
line up.

## .NET Framework is a different story

.NET Framework (the Windows-only 4.x line) has a different lifecycle. Version 4.8.1 is the latest,
and it is supported as a component of Windows, for as long as the Windows version it runs on. It
still gets security and reliability updates, but new features and performance work go into modern
.NET.

Two things are worth knowing:

- **Older 4.x versions are ending.** .NET Framework 4.6.2 reaches end of support on
  January 12, 2027. At the very least, move to 4.8.1.
- **"Supported" is not the same as "moving forward".** An app on .NET Framework won't break
  tomorrow. It also won't get faster, can't adopt new libraries that target only modern .NET, and
  runs only on Windows. The gap between it and modern .NET grows with every release.

For new work, start on modern .NET. For existing .NET Framework apps, plan a migration. You don't
have to rewrite everything at once. Shared libraries can move to .NET Standard 2.0 first, so both
old and new apps can use them while you port the rest piece by piece.

## How to stay current without a big-bang project

Upgrades only hurt when they pile up. A few habits keep them small:

**1. Upgrade the SDK even if you keep the target.** A new SDK can build for all the currently
supported runtimes, so installing it costs nothing and gives you the newest compiler and
analyzers.

**2. Let the build warn you.** Set this in a `Directory.Build.props` at the root of the
repository. The build then warns (NETSDK1239) when the SDK it uses has reached end of life:

```xml
<Project>
  <PropertyGroup>
    <CheckSdkVulnerabilities>true</CheckSdkVulnerabilities>
  </PropertyGroup>
</Project>
```

**3. Check your packages regularly.** These commands list outdated packages, and known
vulnerable ones including transitive dependencies:

```bash
dotnet list package --outdated
dotnet list package --vulnerable --include-transitive
```

**4. Move the target framework every November.** For a project on .NET 8, the change itself is
often one line in the project file:

```xml
<TargetFramework>net10.0</TargetFramework>
```

Then build, read the breaking-change notes for the versions you skipped, update your packages,
and run your tests. A good test suite is what makes this a routine task rather than a gamble.

**5. Use the tooling for the big jumps.** For larger moves, especially .NET Framework to modern
.NET, Microsoft's recommended tool is now the GitHub Copilot modernization agent. It assesses the
solution, writes an upgrade plan you can review, and works through it in small commits. The
older .NET Upgrade Assistant is deprecated. Review every change it makes like any other pull
request.

## Where I land

Treat the .NET version like any other dependency: something you update on a schedule, not
something you touch only when it breaks. The release calendar is predictable, so the upgrade can
be too. Put the November upgrade on the calendar, keep the SDK current, and let the build tell
you when something is out of date.

If you're on .NET 8 or 9 today, you're already past the end-of-support date, so the time to start
is now. Move to .NET 10 or .NET 11; both are supported until November 2028. And if you're on .NET
Framework, start planning the move to modern .NET this year, before the gap gets any wider.

Sources: [Releases and support for .NET](https://learn.microsoft.com/dotnet/core/releases-and-support),
[.NET Framework lifecycle FAQ](https://learn.microsoft.com/lifecycle/faq/dotnet-framework),
[Overview of upgrading .NET apps](https://learn.microsoft.com/dotnet/core/porting/).
