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
| Correction check of a file that has a ChapterDB answer (chapters, a suggestion or skip markers): monthly by default | Same as a lookup: usually 1 unit |
| Test connection | Free (ChapterDB's key check uses no allowance) |
| Sharing your chapters (contribute modes) | **Free**, always |
| Accept, Reject, Undo, the settings page | Free: these work locally and make no request |

Files ChapterDB has nothing for are asked about less and less often: after 1, 3, 7 and 14 days,
then every 30 days while the file stays unchanged. Files with a ChapterDB answer are checked for
corrections on the schedule you choose (**Check matched files for corrections**): every week,
every month (default), every 3 months, or only when the file changes. A changed file, or changed
lookup settings, always cause a fresh lookup. Identical lookups in one run (the same file in two
libraries) are sent once.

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
first scan:     (files ChapterDB has an answer for) + (misses beyond 2,000 a day)
every month:    (files with a ChapterDB answer) × 30 / (days between correction checks)
                + (new files ChapterDB has an answer for)
```

The **Status** section on the settings page shows this estimate for your library.

| Files with a ChapterDB answer | Every week | Every month (default) | Every 3 months | Only when the file changes |
| --- | --- | --- | --- | --- |
| 16 | ~69 units/month | ~16 | ~5 | 0 |
| 100 | ~430 | ~100 | ~33 | 0 |
| 450 | ~1,930 | ~450 | ~150 | 0 |
| 1,500 | ~6,430 | ~1,500 | ~500 | 0 |

(Plus one unit for each new file ChapterDB has an answer for.) A free account's 500 units a
month keep about 450–500 matched files up to date with monthly checks, or about 1,500 with
checks every 3 months. Plugin versions before 0.7.0 checked every day: about 30 units a month
per matched file, so a free account covered about 16 files.

A first scan of a large library can need more units than one month's allowance. The plugin then
fills what it can, pauses lookups when ChapterDB says the allowance is used, and carries on
after it resets.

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
