---
title: Use With an AI Coding Agent
sidebar_label: AI coding agents
slug: /how-to/ai-agents
description: Teach a coding agent the AdCodicem.ValueObjects authoring surface with the value-objects skill of the AdCodicem/skills marketplace, installed as a Claude Code plugin or read as plain Markdown.
---

# Use with an AI coding agent

Because the whole implementation is generated, a model that has never seen this library guesses its surface
wrong: a hand-written factory, a `record struct`, a `JsonConverter` nobody needs, a rule that never runs because
its interface was not declared.

The `value-objects` agent skill states the surface precisely: the attribute options, the hook interfaces, the
wiring of each integration, and every diagnostic with its fix. It lives in the
[AdCodicem/skills](https://github.com/AdCodicem/skills) marketplace, in the `dotnet` plugin, beside skills for
modern C#, ASP.NET Core and EF Core.

This page is about the agent that writes the code. A model your application calls, through tools or structured
output, is [Language models](./language-models.md)'s subject.

## Claude Code

```
/plugin marketplace add AdCodicem/skills
/plugin install dotnet@adcodicem
```

The skill, `/dotnet:value-objects`, loads whenever a project references AdCodicem.ValueObjects, a primitive is being
wrapped in a domain type, or a `VO00xx` diagnostic needs fixing; invoke it by name to load it on purpose.

The plugin this repository used to ship, `adcodicem-valueobjects`, came from a marketplace also named `adcodicem`.
Remove both before adding the new one:

```
/plugin uninstall adcodicem-valueobjects@adcodicem
/plugin marketplace remove adcodicem
```

## Other agents

The skill is plain Markdown under
[`plugins/dotnet/skills/value-objects/`](https://github.com/AdCodicem/skills/tree/main/plugins/dotnet/skills/value-objects):
point any agent at `SKILL.md` and its `references/` folder.

## For assistants that read documentation

This site publishes [`llms.txt`](pathname:///llms.txt), an index of these pages for language models, and
[`llms-full.txt`](pathname:///llms-full.txt), the documentation of the latest release in a single Markdown file.
