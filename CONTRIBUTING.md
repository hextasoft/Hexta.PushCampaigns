# Contributing

Thank you for helping. Bug reports and questions: open an issue. Security problems: email support@hextasoft.com
privately, not in a public issue.

## Every change keeps the docs current

The [wiki](https://github.com/hextasoft/Hexta.PushCampaigns/wiki) is where people learn the packages step by step. A
change is not finished until the documentation says what the code now does:

- **The wiki page** for the area you changed (see the page list in its sidebar). New options, routes, methods,
  messages or steps get a step or a row; renamed or removed ones are fixed; new rules and limits are explained.
- **The README** of the package you changed (`README.md`, `clients/*/README.md`, `clients/flutter/hexta_push/README.md`).
- **`docs/`** when the design or the HTTP contract changes (`docs/http-api.md`, `docs/api-design.md`, an ADR for a
  decision).
- **`CHANGELOG.md`** for anything a user of the packages would notice.

The wiki is its own git repository (`https://github.com/hextasoft/Hexta.PushCampaigns.wiki.git`). Edit it in the same
piece of work as the code, and say in the pull request which pages you changed.

## Pull request checklist

- [ ] Tests added or updated; `dotnet test` and the client tests pass.
- [ ] Wiki pages updated (list them), or "no wiki change" with the reason.
- [ ] README, `docs/` and `CHANGELOG.md` updated where they apply.
- [ ] No product or customer names in code, samples or docs: use neutral examples such as "Example Shop".
