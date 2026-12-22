---
name: quick-start-checklist
description: Turns the user's App Rack quick start tips into a short step-by-step checklist. Use when the user asks how to start with App Rack, what to do next, or wants their quick start tips as a plan.
license: MIT
---

# Quick start checklist

A demo skill. The App Rack MCP server ships it through the MCP Skills extension (SEP-2640), next to its tools:
the tool returns the data, this skill says how to work with it.

## Steps

1. Call the `get-quick-start-tips` tool of this server. It returns the tips in the order the user arranged them.
2. If there are no tips, tell the user to add some in the Start app (`/quickstart/`) and stop.
3. Turn every tip into one checklist item: a short imperative title, then one sentence taken from its description.
4. Keep the user's order and their wording. Never add tips that are not in the result.
5. Format the answer with the template in [checklist-template.md](checklist-template.md).
