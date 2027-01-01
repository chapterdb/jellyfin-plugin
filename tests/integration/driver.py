# Drives one Jellyfin server through the integration scenarios. Runs inside the test network (see
# run.sh), next to the Jellyfin container ("jellyfin") and the mock ChapterDB ("mock"); neither can
# reach the internet. Prints one "RESULT {json}" line per check.
#   python driver.py <phase> [args]
import datetime
import json
import re
import sys
import time
import urllib.error
import urllib.request

JF = "http://jellyfin:8096"
MOCK = "http://mock:8080"
PLUGIN = "108c71eb-b0db-4a22-96e5-125287d8bb3c"
KEY = "it-valid-key"
AUTH = 'MediaBrowser Client="it", Device="it", DeviceId="cdb-it", Version="1.0"'
token = None
failures = 0


def http(method, url, body=None, headers=None, timeout=60, raw=False):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(url, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    req.add_header("Authorization", AUTH + (f', Token="{token}"' if token else ""))
    for k, v in (headers or {}).items():
        req.add_header(k, v)
    with urllib.request.urlopen(req, timeout=timeout) as r:
        text = r.read()
        if raw:
            return text
        return json.loads(text) if text.strip() else None


def jf(method, path, body=None, **kw):
    return http(method, JF + path, body, **kw)


def mock(method, path, body=None):
    return http(method, MOCK + path, body)


def result(name, ok, **details):
    global failures
    failures += 0 if ok else 1
    print("RESULT " + json.dumps({"check": name, "ok": bool(ok), **details}), flush=True)


def wait_ready(limit=300):
    end = time.time() + limit
    while time.time() < end:
        try:
            http("GET", JF + "/System/Info/Public", timeout=5)
            return True
        except Exception:
            time.sleep(2)
    raise SystemExit("Jellyfin did not come up")


def login():
    global token
    wait_ready()
    for _ in range(90):  # 10.11+ answers before its startup migrations finish
        try:
            info = jf("GET", "/System/Info/Public")
            if info.get("StartupWizardCompleted"):
                break
            jf("POST", "/Startup/Configuration", {"UICulture": "en-US", "MetadataCountryCode": "US", "PreferredMetadataLanguage": "en"})
            jf("GET", "/Startup/User")
            jf("POST", "/Startup/User", {"Name": "it", "Password": "it-password"})
            jf("POST", "/Startup/Complete")
            break
        except Exception:
            time.sleep(2)
    for _ in range(60):
        try:
            token = jf("POST", "/Users/AuthenticateByName", {"Username": "it", "Pw": "it-password"})["AccessToken"]
            return
        except Exception:
            time.sleep(2)
    raise SystemExit("could not sign in")


def user_id():
    return jf("GET", "/Users")[0]["Id"]


def plugin():
    return next((p for p in jf("GET", "/Plugins") if p["Name"] == "ChapterDB"), None)


def restart():
    try:
        jf("POST", "/System/Restart")
    except Exception:
        pass
    time.sleep(8)
    login()


def task_id(key):
    return next(t["Id"] for t in jf("GET", "/ScheduledTasks") if t["Key"] == key)


def last_result(tid):
    return jf("GET", f"/ScheduledTasks/{tid}").get("LastExecutionResult") or {}


def seconds(res):
    def parse(value):
        value = re.sub(r"(\.\d{6})\d*", r"\1", value).replace("Z", "+00:00")
        return datetime.datetime.fromisoformat(value)
    try:
        return round((parse(res["EndTimeUtc"]) - parse(res["StartTimeUtc"])).total_seconds(), 1)
    except (KeyError, ValueError):
        return None


def wait_task(key, before, limit=7200):
    """Waits until the task has a newer result than `before` (its EndTimeUtc when it was started)."""
    tid = task_id(key)
    end = time.time() + limit
    while time.time() < end:
        t = jf("GET", f"/ScheduledTasks/{tid}")
        res = t.get("LastExecutionResult") or {}
        if t["State"] == "Idle" and res.get("EndTimeUtc") != before:
            return res
        time.sleep(0.5)
    raise SystemExit(f"task {key} did not finish")


def start_task(key):
    tid = task_id(key)
    before = last_result(tid).get("EndTimeUtc")
    jf("POST", f"/ScheduledTasks/Running/{tid}")
    return before


def run_task(key="ChapterDBFetchChapters"):
    res = wait_task(key, start_task(key))
    return res, seconds(res)


def scan():
    return run_task("RefreshLibrary")[1]


def config(**changes):
    c = jf("GET", f"/Plugins/{PLUGIN}/Configuration")
    c.update(changes)
    jf("POST", f"/Plugins/{PLUGIN}/Configuration", c)
    return jf("GET", f"/Plugins/{PLUGIN}/Configuration")


def set_key(key):
    return jf("POST", "/ChapterDB/ApiKey", {"ApiKey": key})


def status():
    return jf("GET", "/ChapterDB/Status")


def add_library(name, path):
    options = {
        "EnableRealtimeMonitor": False, "EnableChapterImageExtraction": False,
        "ExtractChapterImagesDuringLibraryScan": False, "EnableTrickplayImageExtraction": False,
        "ExtractTrickplayImagesDuringLibraryScan": False, "SaveLocalMetadata": False,
        "EnableInternetProviders": False, "AutomaticRefreshIntervalDays": 0,
        "PathInfos": [{"Path": path}],
        "TypeOptions": [{"Type": "Movie", "MetadataFetchers": [], "ImageFetchers": [], "MetadataFetcherOrder": [], "ImageFetcherOrder": []}],
    }
    q = urllib.parse.urlencode({"name": name, "collectionType": "movies", "refreshLibrary": "false"})
    jf("POST", f"/Library/VirtualFolders?{q}", {"LibraryOptions": options})


def remove_libraries():
    for folder in jf("GET", "/Library/VirtualFolders"):
        jf("DELETE", "/Library/VirtualFolders?" + urllib.parse.urlencode({"name": folder["Name"], "refreshLibrary": "true"}))


def movies():
    q = urllib.parse.urlencode({"Recursive": "true", "IncludeItemTypes": "Movie", "Fields": "Chapters,Path", "userId": user_id()})
    return {i["Name"]: i for i in jf("GET", f"/Items?{q}")["Items"]}


def chapters(item):
    return [c.get("Name") for c in item.get("Chapters") or []]


def segments(item):
    return sorted(s["Type"] for s in jf("GET", f"/MediaSegments/{item['Id']}")["Items"])


# ---- phases ---------------------------------------------------------------------------------------

def phase_setup():
    login()
    jf("POST", "/Repositories", [{"Name": "ChapterDB (test)", "Url": MOCK + "/manifest.json", "Enabled": True}])
    result("setup", True, server=jf("GET", "/System/Info/Public")["Version"])


def phase_install(version):
    login()
    q = urllib.parse.urlencode({"assemblyGuid": PLUGIN, "version": version, "repositoryUrl": MOCK + "/manifest.json"})
    jf("POST", f"/Packages/Installed/ChapterDB?{q}")
    for _ in range(120):  # the download and unpack run in the background; then it waits for a restart
        time.sleep(1)
        if any(p.get("Version") == version for p in jf("GET", "/Plugins")):
            break
    restart()
    p = plugin()
    result(f"install {version}", p is not None and p["Version"] == version and p["Status"] == "Active",
           status=p and p["Status"], version=p and p["Version"])


def phase_update(version):
    """Publishes the new version in the repository and lets Jellyfin's own plugin update task fetch it."""
    login()
    mock("POST", "/_publish", {"version": version.rsplit(".", 1)[0]})
    run_task("PluginUpdates")
    restart()
    p = plugin()
    result(f"update to {version} by Jellyfin's update task", p is not None and p["Version"] == version and p["Status"] == "Active",
           status=p and p["Status"], version=p and p["Version"])


def phase_uninstall():
    login()
    p = plugin()
    jf("DELETE", f"/Plugins/{p['Id']}/{p['Version']}")
    restart()
    after = plugin()
    result("uninstall", after is None or after["Status"] in ("Deleted", "NotSupported", "Disabled"),
           status=after and after["Status"])


def phase_upgraded_settings():
    """After updating from 0.6.0: the settings carried over, the key stayed and is not readable."""
    login()
    c = jf("GET", f"/Plugins/{PLUGIN}/Configuration")
    result("settings kept after update", c.get("HasApiKey") is True and "ApiKey" not in c and c.get("IncludePending") is False
           and c.get("CorrectionCheckDays") == 30, config={k: c.get(k) for k in ("ApiUrl", "HasApiKey", "IncludePending", "CorrectionCheckDays")})
    # New API use is opt-in for an updated installation.
    result("skip-marker lookups for own chapters are off after the update", c.get("SkipMarkersForOwnChapters") is False,
           value=c.get("SkipMarkersForOwnChapters"))


def phase_legacy_config():
    """Configures 0.6.0 the way its page did (the key is a plain field there)."""
    login()
    c = jf("GET", f"/Plugins/{PLUGIN}/Configuration")
    c.update(ApiUrl="http://mock:8080", ApiKey=KEY, IncludePending=False)
    jf("POST", f"/Plugins/{PLUGIN}/Configuration", c)
    result("0.6.0 configured", True)


def phase_scenarios():
    login()
    mock("POST", "/_reset")
    config(ApiUrl="http://mock:8080", EnrichLibrary=True, ShareChapters=False, IncludePending=True, SkipMarkersForOwnChapters=True)
    set_key(KEY)
    c = jf("GET", f"/Plugins/{PLUGIN}/Configuration")
    result("key is write-only", "ApiKey" not in c and c["HasApiKey"] is True)

    good = jf("POST", "/ChapterDB/TestConnection", {})
    result("test connection: saved key", good["Ok"] and good["Scopes"] == ["read", "submit"] and not good["Https"]
           and any("not encrypted" in w for w in good["Warnings"]), message=good["Message"])
    bad = jf("POST", "/ChapterDB/TestConnection", {"ApiKey": "it-wrong-key"})
    result("test connection: invalid key", not bad["Ok"] and "did not accept" in bad["Message"], message=bad["Message"])
    result("test connection never returns a key", KEY not in json.dumps(good) and "it-wrong-key" not in json.dumps(bad))

    remove_libraries()
    add_library("Scenario", "/media/scenario")
    scan()  # the plugin runs after the scan
    items = movies()
    named, approx, markers, embedded, missing = (items.get(n) for n in (
        "Exact Named", "Approximate", "Markers Only", "Embedded Chapters", "Not In ChapterDB"))
    result("exact match: named chapters", chapters(named) == ["Cold Open", "The Station", "The Bridge"], chapters=chapters(named))
    result("exact match: intro and credits", segments(named) == ["Intro", "Outro"], segments=segments(named))
    result("approximate match is only suggested", chapters(approx) == [] and segments(approx) == [],
           chapters=chapters(approx))
    suggestions = jf("GET", "/ChapterDB/Suggestions")
    result("suggestion listed", [s["Name"] for s in suggestions] == ["Approximate"], suggestions=[s["Name"] for s in suggestions])
    result("markers-only match gives segments", chapters(markers) == [] and segments(markers) == ["Intro", "Outro"],
           segments=segments(markers))
    result("embedded chapters kept", chapters(embedded) == ["Part One", "Part Two", "Part Three", "Part Four"], chapters=chapters(embedded))
    result("embedded chapters get skip markers", segments(embedded) == ["Intro", "Outro"], segments=segments(embedded))
    result("no match: nothing changed", chapters(missing) == [] and segments(missing) == [])
    st = status()["LastRun"]
    stats = mock("GET", "/_stats")
    ua = [k for k in stats if k.startswith("ua:")]
    result("status after run", st["Outcome"] == "completed" and st.get("ChargedLookups") == 4 and st.get("Misses") == 1,
           run={k: st.get(k) for k in ("Outcome", "Requests", "ChargedLookups", "Misses", "Counts")})
    result("user agent names the build", len(ua) == 1 and "jellyfin-plugin-chapterdb/0.8.0." in ua[0], ua=ua)

    accepted = jf("POST", f"/ChapterDB/Suggestions/{approx['Id'].replace('-', '')}/Accept")
    items = movies()
    result("accept suggestion", accepted["Message"] == "Applied." and chapters(items["Approximate"]) == ["Opening", "Part A", "Ending"],
           message=accepted["Message"])
    undone = jf("POST", f"/ChapterDB/Applied/{approx['Id'].replace('-', '')}/Undo")
    items = movies()
    result("undo", undone["Message"].startswith("Undone") and chapters(items["Approximate"]) == [], message=undone["Message"])

    before = mock("GET", "/_stats").get("requests", 0)
    run_task()
    after = mock("GET", "/_stats").get("requests", 0)
    result("second run asks nothing new", after == before, requests=after - before)

    config(ShareChapters=True, EnrichLibrary=True)
    run_task()
    submits = mock("GET", "/_submits")
    text = json.dumps(submits)
    result("contribution sent for the file with own chapters", len(submits) == 1
           and [c["name"] for c in submits[0]["chapters"]] == ["Part One", "Part Two", "Part Three", "Part Four"],
           submits=len(submits))
    result("contribution has no paths or file names", not any(s in text for s in ("/media", ".mkv", "Embedded Chapters (2020)")),
           fields=sorted(submits[0]["release"].keys()) if submits else None)
    config(ShareChapters=False)


def fault(mode, host):
    mock("POST", "/_mode", {"mode": mode})
    config(ApiUrl=f"http://{host}:8080")  # another name for the mock: new lookup settings, so every file is asked again
    before = mock("GET", "/_stats").get("requests", 0)
    last, seconds = run_task()
    mock("POST", "/_mode", {"mode": "normal"})
    st = status()["LastRun"]
    return st, last.get("Status"), seconds, mock("GET", "/_stats").get("requests", 0) - before


def phase_faults():
    login()
    checks = {
        "unauthorized": lambda st, task: st["Outcome"] == "stopped" and "rejected the API key" in (st.get("Message") or ""),
        "quota": lambda st, task: st["Outcome"] == "stopped" and st["Requests"] == 1,
        "ratelimit": lambda st, task: st["Outcome"] == "completed" and st.get("Failures", 0) == 0,
        "malformed": lambda st, task: st["Outcome"] == "completed" and st.get("Counts", {}).get("failed", 0) >= 1,
        "error500": lambda st, task: st["Outcome"] == "completed" and st.get("Counts", {}).get("failed", 0) >= 1,
        "drop": lambda st, task: st["Outcome"] == "completed" and st.get("Counts", {}).get("failed", 0) >= 1,
        "slow": lambda st, task: st["Outcome"] == "completed" and any("in time" in e for e in st.get("Errors", [])),
    }
    for i, (mode, check) in enumerate(checks.items(), 1):
        st, task, seconds, requests = fault(mode, f"mock{i}")
        result(f"fault: {mode}", check(st, task) and task == "Completed", outcome=st["Outcome"], task=task, seconds=seconds,
               requests=requests, counts=st.get("Counts"), message=st.get("Message"), errors=st.get("Errors", [])[:2])
    items = movies()
    result("faults left applied chapters alone", chapters(items["Exact Named"]) == ["Cold Open", "The Station", "The Bridge"]
           and segments(items["Exact Named"]) == ["Intro", "Outro"])
    config(ApiUrl="http://mock:8080")


def phase_concurrent():
    """A slow ChapterDB keeps the scheduled run busy while a library scan starts its own run."""
    login()
    mock("POST", "/_mode", {"mode": "slow"})
    config(ApiUrl="http://mock8:8080")
    before = start_task("ChapterDBFetchChapters")
    time.sleep(3)
    scan()
    last = wait_task("ChapterDBFetchChapters", before)
    mock("POST", "/_mode", {"mode": "normal"})
    config(ApiUrl="http://mock:8080")
    items = movies()
    result("concurrent scan and task", last.get("Status") == "Completed"
           and chapters(items["Exact Named"]) == ["Cold Open", "The Station", "The Bridge"], task=last.get("Status"))


def phase_scale(n):
    n = int(n)
    login()
    set_key("")  # nothing runs during the scan; the measured run comes after
    remove_libraries()
    scan()  # drops the previous library's items
    add_library(f"Scale {n}", f"/media/scale{n}")
    scan_seconds = scan()
    count = jf("GET", "/Items?" + urllib.parse.urlencode({"Recursive": "true", "IncludeItemTypes": "Movie", "Limit": 0,
                                                         "userId": user_id()}))["TotalRecordCount"]
    mock("POST", "/_reset")
    set_key(KEY)
    last, first_seconds = run_task()
    first = mock("GET", "/_stats")
    st = status()
    last2, second_seconds = run_task()
    second = mock("GET", "/_stats")
    result(f"scale {n}", last.get("Status") == "Completed" and last2.get("Status") == "Completed" and count == n
           and st["Estimate"]["TrackedFiles"] == n, items=count, task=[last.get("Status"), last2.get("Status")], scan_seconds=scan_seconds,
           first_run={"seconds": first_seconds, "requests": first.get("requests", 0), "charged": first.get("charged", 0),
                      "misses": first.get("miss", 0), "max_concurrent": first.get("max_concurrent"),
                      "outcome": st["LastRun"]["Outcome"], "failures": st["LastRun"].get("Failures", 0), "counts": st["LastRun"].get("Counts")},
           second_run={"seconds": second_seconds, "requests": second.get("requests", 0) - first.get("requests", 0)},
           estimate=st["Estimate"])


def phase_start_task():
    login()
    config(ApiUrl="http://mock9:8080")
    start_task("ChapterDBFetchChapters")
    result("task started", True)


def phase_after_crash():
    login()
    p = plugin()
    last, seconds = run_task()
    st = status()["LastRun"]
    result("recovers after a crash", p["Status"] == "Active" and last.get("Status") == "Completed" and st["Outcome"] == "completed",
           task=last.get("Status"), outcome=st["Outcome"], seconds=seconds, errors=st.get("Errors", [])[:2])


import urllib.parse  # noqa: E402

if __name__ == "__main__":
    phase, args = sys.argv[1], sys.argv[2:]
    globals()["phase_" + phase.replace("-", "_")](*args)
    sys.exit(1 if failures else 0)
