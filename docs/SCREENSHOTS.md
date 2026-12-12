# Screenshots

The README's pictures (F-092) come from the dev stack running against the mock Azure DevOps Server, never from a real server. Retake them only when pages change and someone asks: every image stays in the git history for good, so the clone grows with each refresh.

## Rules

- Only mock data: the multi scenario (the large scenario plus a second collection, Archive), the mock's connection ("Demo DevOps"), and the development user. Check every image before committing it: no real server, person, address, or file.
- Fresh data: wait until every collector job is `ok` and the platform is up, so no page shows "Data is stale", "Not collected yet", or a degraded server band.
- The dark theme (the browser's default when no theme was chosen).
- WebP, each file under 400 KB and docs/images under 8 MB together. `tests/AdoPulse.Architecture.Tests/ReadmeImagesTests.cs` checks the sizes, that every image the README shows exists and has alt text, and that the README and this page list every file below.

## Taking them

1. Back up `src/AdoPulse.Api/data` (the preview writes to the development database), then start the dev stack with the multi scenario:

   ```bash
   docker compose -f compose.dev.yaml run --rm --service-ports -e MockAdo__Scenario=multi dev ./scripts/dev-stack.sh
   ```

2. In Settings, save the mock connection again with the access token the dev stack prints (`local-pat-...`), so the collector can read the mock.
3. Wait until the Overview shows every collector job as ok and the Platform page shows the server as up (about 15 minutes after a restart). The Agents page's chart over 24 hours needs at least two hours of collected history to draw a line.
4. On the Trends page, mark four pipelines as deployments (Billing Deploy, Identity Release, Payments Release, Platform Release), so the DORA figures show values and the list of marked pipelines stays one line.
5. Take each page with a headless browser that is already on the machine (Edge or Chrome; nothing is installed for this). The file extension picks the format. For example, on Windows in Git Bash:

   ```bash
   edge="/c/Program Files (x86)/Microsoft/Edge/Application/msedge.exe"
   "$edge" --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 \
     --window-size=1600,1000 --virtual-time-budget=20000 \
     --screenshot="$PWD/docs/images/agents.webp" http://localhost:5173/agents
   ```

6. Restore the backed-up database when done.

## The files

Pages, at 1600×1000:

| File | Page |
|---|---|
| `docs/images/overview.webp` | `/` |
| `docs/images/agents.webp` | `/agents` |
| `docs/images/queue.webp` | `/queue` |
| `docs/images/pipelines.webp` | `/pipelines` |
| `docs/images/failures.webp` | `/failures` |
| `docs/images/alerts.webp` | `/alerts` |
| `docs/images/work-items.webp` | `/work-items` |
| `docs/images/attachments.webp` | `/attachments` |
| `docs/images/tests.webp` | `/tests` |
| `docs/images/pull-requests.webp` | `/pull-requests` |
| `docs/images/trends.webp` | `/trends` |
| `docs/images/environments.webp` | `/environments` |
| `docs/images/usage.webp` | `/usage` |
| `docs/images/tasks.webp` | `/tasks` |
| `docs/images/platform.webp` | `/platform` |
| `docs/images/access.webp` | `/access?project=Platform` |
| `docs/images/settings.webp` | `/settings` |

The wall, at 1920×1080:

| File | Address |
|---|---|
| `docs/images/wall.webp` | `/wall` |
| `docs/images/wall-scene.webp` | `/wall?rotate=15&scenes=pipelines`, taken after the first change of scene (a virtual time budget of about 19 seconds) |

## Other images

| File | How it is made |
|---|---|
| `docs/images/architecture-diagram.webp` | The README's architecture diagram, generated with gitdiagram.com from this repository, then saved as WebP at 1600 pixels wide with the headless browser as in step 5 (load the PNG in a page of that size and take a screenshot). It is not retaken with the pages. |
