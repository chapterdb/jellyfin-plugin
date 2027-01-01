# Free and paid use

**Everything in this plugin is free.** The plugin has no paid features, no licence key and no
feature switches that depend on a membership. What differs between ChapterDB accounts is how
many API lookups the account can make. A membership raises that allowance, and so does
contributing.

The numbers below are ChapterDB's published allowances in January 2027. ChapterDB can change
them. The current figures are always on [chapterdb.net/membership](https://chapterdb.net/membership),
and your own usage is at **Account → Usage**.

## What the plugin uses

| Plugin activity | Cost |
| --- | --- |
| Lookup that returns chapters for a file (exact match or suggestion) | 1 API unit per chapter set returned (usually 1) |
| Lookup that finds nothing for a file | Free, from a separate allowance of **2,000 a day** (resets 00:00 UTC). After that, 1 unit each. Free misses still need at least one unit left in the month. |
| Daily re-check of a file that has ChapterDB chapters, or a waiting suggestion | Same as a lookup: usually 1 unit |
| Sharing your chapters (contribute modes) | **Free**, always |
| Accept, Reject, Undo, the settings page | Free: these work locally and make no request |

Files ChapterDB has nothing for are asked about less and less often: after 1, 3, 7 and 14 days,
then every 30 days while the file stays unchanged. Files with ChapterDB chapters are checked
daily so corrections and withdrawals reach you quickly.

## Allowances

| Account | Price | API units a month | API keys | Requests a minute |
| --- | --- | --- | --- | --- |
| Free account | $0 | 500 | 1 | 15 |
| Contributor (earned) | $0 | 5,000 | 2 | 30 |
| Established contributor (earned) | $0 | 25,000 | 3 | 60 |
| Trusted contributor (earned) | $0 | 100,000 | 4 | 120 |
| Supporter | $4.99/month | 25,000 | 5 | 60 |
| Supporter Plus | $9.99/month | 100,000 | 10 | 120 |
| Patron | $19.99/month | 250,000 | 15 | 300 |

- Earned levels come from accepted chapter contributions and corrections. See the
  [membership page](https://chapterdb.net/membership) for the requirements.
- Earned and paid allowances add together, up to 350,000 units a month per account.
- Monthly allowances reset on the 1st at 00:00 UTC. All keys on an account share one allowance.
- The plugin needs an API key, so it always uses an account's allowance. It cannot use the
  allowance for visitors without an account.
- The plugin handles the request-rate limits itself: it waits and retries, so a first scan of a
  large library simply takes longer on a free account.

## Estimating what your library needs

Roughly, per month:

```
first scan:     (files ChapterDB has chapters for) + (misses beyond 2,000 a day)
every month:    30 × (files with ChapterDB chapters + waiting suggestions)
```

The daily re-checks dominate. As an example, a library where 50 files end up with ChapterDB
chapters uses about 1,500 units a month for re-checks alone. That is more than a free account's
500, so the free allowance would run out in about ten days.

## When the allowance runs out

- Lookups pause until the allowance resets on the 1st. The plugin logs
  `ChapterDB paused read requests until a later scan` and tries again on later runs.
- **Chapters already applied stay** on your items. Skip markers keep working.
- Sharing (contribute modes) continues, because it doesn't use the allowance.
- Running out never costs you anything: there is no pay-per-use billing.

## Commercial use

Personal plans cover personal servers. Running the plugin for customers, or as part of a
commercial service, needs a separate agreement with ChapterDB. See the API Terms on
[chapterdb.net/legal](https://chapterdb.net/legal).
