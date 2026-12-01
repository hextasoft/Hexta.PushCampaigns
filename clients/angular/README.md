# Angular workspace: @hexta/push-campaigns

| Project | What it is |
|---|---|
| `projects/push-campaigns` | The library `@hexta/push-campaigns` ([README](projects/push-campaigns/README.md)) |
| `projects/demo` | A small app that shows the pages against a pretend server in the browser, or a real one (`?api=http://localhost:5180/api/push`, see the library README) |

```bash
npm ci
npx ng serve demo                          # try the pages
npx ng test push-campaigns --watch=false   # unit tests (Vitest)
npx ng build push-campaigns                # → dist/push-campaigns
npx ng build demo
```

Angular 22, the same major version as the first product that uses it.
