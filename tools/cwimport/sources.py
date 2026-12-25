"""Finds a scene's files: a web address, a folder, or a file."""
import json
import os
import re
import urllib.error
import urllib.parse
import urllib.request

SUPERSPLAT = "https://d28zzqy0iyovbz.cloudfront.net"
SCENE_ID = re.compile(r"^[0-9a-f]{6,32}$")
MOST_BYTES = 2 << 30


def fetch(url):
    request = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0 (map importer)"})
    with urllib.request.urlopen(request, timeout=60) as r:
        data = r.read(MOST_BYTES + 1)
        kind = r.headers.get("Content-Type", "")
    if len(data) > MOST_BYTES:
        raise ValueError(f"{url} is larger than 2 GB")
    if "text/html" in kind:
        raise FileNotFoundError(url)  # Some hosts answer a missing file with a page and status 200.
    return data


class Remote:
    def __init__(self, base):
        self.base = base

    def read(self, name):
        try:
            return fetch(f"{self.base}/{urllib.parse.quote(name)}")
        except urllib.error.HTTPError as e:
            if e.code in (403, 404):
                raise FileNotFoundError(f"{self.base}/{name}") from None
            raise


class Folder:
    def __init__(self, base):
        self.base = base

    def read(self, name):
        path = os.path.realpath(os.path.join(self.base, name))
        if not path.startswith(os.path.realpath(self.base) + os.sep):
            raise ValueError(f"{name} points outside the scene folder")
        with open(path, "rb") as f:
            return f.read()


def open_scene(address):
    """(reader, notes) for a scene link or a folder holding meta.json. Notes: title, author, license when known."""
    if not re.match(r"https?://", address):
        return Folder(address), {}
    url = urllib.parse.urlsplit(address)
    origin = f"{url.scheme}://{url.netloc}"
    scene = urllib.parse.parse_qs(url.query).get("scene", [None])[0]
    if url.netloc.endswith("superspl.at"):
        scene = url.path.rstrip("/").split("/")[-1]
    if not scene:
        return Remote(address.rsplit("/", 1)[0] if address.endswith(".json") else address.rstrip("/")), {}
    if not SCENE_ID.match(scene):
        raise ValueError(f"{scene!r} is not a scene id")
    # The simulator keeps some scenes itself and takes the rest from SuperSplat.
    for host in ([f"{origin}/scenes"] if not url.netloc.endswith("superspl.at") else []) + [SUPERSPLAT]:
        for version in range(1, 65):
            candidate = Remote(f"{host}/{scene}/v{version}")
            try:
                candidate.read("settings.json")
            except FileNotFoundError:
                break
            found = candidate
        if version > 1:
            return found, _notes(origin, scene)
    raise FileNotFoundError(f"scene {scene} was not found")


def _notes(origin, scene):
    try:
        listing = json.loads(fetch(f"{origin}/fly/showcase.json"))
    except (OSError, ValueError):
        return {}
    waiting = [listing]
    while waiting:
        item = waiting.pop()
        if isinstance(item, dict):
            if item.get("id") == scene:
                return {k: item[k] for k in ("title", "author", "license") if item.get(k)}
            waiting += item.values()
        elif isinstance(item, list):
            waiting += item
    return {}
