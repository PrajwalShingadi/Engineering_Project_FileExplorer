"""Joins the shots of tests/Screens/Film.cs into short videos.

    python3 tools/film.py <folder with the shots and marks.txt> <folder for the videos> [film ...]
    SIZE=2 python3 tools/film.py ...                    3840 x 2160 in place of 1920 x 1080
    VOICE=<folder> SPEAKER=bm_george python3 ...        with a voice: the folder holds kokoro.onnx and voices.bin

Needs Pillow, numpy and ffmpeg; for the voice also kokoro-onnx (the Kokoro voices, Apache 2.0, made on this machine). Everything on screen is the real app with made-up projects; only the pointer, the
captions, the "In File Explorer" card and the first and last cards are drawn here. Places are in the app's own pixels
(1440 x 921), as printed by Film.cs, so a moved button is found again by itself.
"""
import math
import os
import subprocess
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
FONTS = os.path.join(HERE, "..", "src", "App", "Fonts")
Z = int(os.environ.get("SIZE", "1"))  # every place and size below is for 1920 x 1080, times this
W, H, FPS = 1920 * Z, 1080 * Z, 30
VIEW = (60 * Z, 156 * Z, 1800 * Z, 900 * Z)  # where the app shows: left, top, width, height
CANVAS, SURFACE, LINE, INK, MUTED, FAINT, ACCENT = "#0A0A0B", "#131315", "#2A2A2F", "#F4F4F5", "#A1A1A8", "#7C7C85", "#FF5B1F"
ADDRESS = "github.com/PrajwalShingadi/Engineering_Project_FileExplorer"


def font(size, weight="SemiBold", mono=False):
    family = "GeistMono" if mono else "Geist"
    return ImageFont.truetype(os.path.join(FONTS, family, f"{family}-{weight}.ttf"), size * Z)


def ease(x):
    x = min(1.0, max(0.0, x))
    return 4 * x ** 3 if x < 0.5 else 1 - (-2 * x + 2) ** 3 / 2


def out(x):
    x = min(1.0, max(0.0, x))
    return 1 - (1 - x) ** 3


def squircle(size, box, radius, fill, sharp=4):
    """A mask with one smooth-cornered box."""
    mask = Image.new("L", (size[0] * sharp, size[1] * sharp), 0)
    x, y, w, h = (v * sharp for v in box)
    r = radius * sharp
    points = []
    for cx, cy, start in ((x + w - r, y + r, -90), (x + w - r, y + h - r, 0), (x + r, y + h - r, 90), (x + r, y + r, 180)):
        for i in range(25):
            a = math.radians(start + i * 90 / 24)
            c, s = math.cos(a), math.sin(a)
            points.append((cx + math.copysign(abs(c) ** 0.8, c) * r, cy + math.copysign(abs(s) ** 0.8, s) * r))
    ImageDraw.Draw(mask).polygon(points, fill=fill)
    return mask.resize(size, Image.LANCZOS)


def logo(size):
    """The app's icon."""
    return Image.open(os.path.join(HERE, "..", "docs", "images", "logo.png")).convert("RGBA").resize((size * Z, size * Z), Image.LANCZOS)


class Shots:
    """The pictures of one film, each put together from what changed, and the places on them."""

    def __init__(self, folder, film):
        self.folder, self.film, self.names, self.pictures, self.places = folder, film, [], [], {}
        self.sharp = 1  # how many picture points there are to one of the app's own
        now = None
        for line in open(os.path.join(folder, "marks.txt"), encoding="utf-8"):
            kind, _, rest = line.rstrip("\n").partition(" ")
            part = rest.split("|")
            if part[0] != film:
                continue
            if kind == "SHOT":
                x, y, w, h, full_w, full_h = map(int, part[3:9])
                now = Image.new("RGB", (full_w, full_h)) if now is None else now.copy()
                if w > 0:
                    now.paste(Image.open(os.path.join(folder, f"{film}.{part[1]}.png")).convert("RGB"), (x, y))
                self.names.append(part[2])
                self.pictures.append(now)
                self.sharp = round(full_w / 1440)
            elif kind == "MARK":
                self.places.setdefault(part[2], []).append((int(part[1]), tuple(map(float, part[3:7]))))

    def number(self, name, nth=0):
        return [i for i, n in enumerate(self.names) if n == name][nth]

    def place(self, mark, shot=None):
        """The middle of something on screen, as last seen at a shot."""
        seen = [p for n, p in self.places[mark] if shot is None or n <= shot]
        x, y, w, h = seen[-1]
        return x + w / 2, y + h / 2


class Video:
    def __init__(self, shots):
        self.shots = shots
        self.screens, self.cameras, self.points, self.clicks = [], [], [], []
        self.captions, self.cards, self.glide, self.titles, self.voice = [], [], None, [], []
        self.length = 0.0
        self.back = self.backdrop()
        self.mask = squircle(VIEW[2:], (0, 0, *VIEW[2:]), 34 * Z, 255, 2)
        rim = np.asarray(self.mask, np.int16) - np.asarray(squircle(VIEW[2:], (2 * Z, 2 * Z, VIEW[2] - 4 * Z, VIEW[3] - 4 * Z), 32 * Z, 255, 2), np.int16)
        self.rim = Image.fromarray(np.clip(rim, 0, 255).astype(np.uint8))
        self.kept = (None, None)
        self.texts = {}

    # ---- the script ----

    def show(self, t, shot, fade=0.2):
        self.screens.append((t, shot if isinstance(shot, int) else self.shots.number(shot), fade))

    def look(self, t, x, y, w, move=0.8):
        """The camera: the middle of what it sees, how wide that is, and how long it takes to get there."""
        self.cameras.append((t, (x, y, w), move))

    def point(self, t, x, y, move=0.55):
        self.points.append((t, (x, y), move))

    def click(self, t, x, y, move=0.55):
        self.point(t - move - 0.04, x, y, move)
        self.clicks.append((t, x, y))

    def say(self, start, end, text):
        self.captions.append((start, end, text))

    # ---- drawing ----

    @staticmethod
    def backdrop():
        back = Image.new("RGB", (W, H), CANVAS)
        draw = ImageDraw.Draw(back)
        for x in range(30 * Z, W, 40 * Z):
            for y in range(30 * Z, H, 40 * Z):
                draw.ellipse((x - Z, y - Z, x + Z, y + Z), fill="#19191C")
        return back

    def text(self, words, f, colour):
        key = (words, f.path, f.size, colour)
        if key not in self.texts:
            left, top, right, bottom = f.getbbox(words)
            tile = Image.new("RGBA", (right + 8 * Z, f.size + f.size // 2), (0, 0, 0, 0))
            ImageDraw.Draw(tile).text((2, 0), words, font=f, fill=colour)
            self.texts[key] = tile
        return self.texts[key]

    @staticmethod
    def put(frame, tile, x, y, opacity=1.0):
        if opacity <= 0:
            return
        if opacity < 1:
            tile = tile.copy()
            tile.putalpha(tile.getchannel("A").point(lambda a: int(a * opacity)))
        frame.paste(tile, (round(x), round(y)), tile)

    @staticmethod
    def track(steps, t, blend):
        """The value of a list of (start, value, duration) at a time, moving smoothly from one to the next."""
        value = steps[0][1]
        for start, to, move in steps[1:]:
            if t < start:
                break
            value = to if t >= start + move else blend(value, to, ease((t - start) / move))
        return value

    def screen(self, t):
        before, now, share = None, self.screens[0][1], 1.0
        for start, shot, fade in self.screens:
            if t < start:
                break
            before, now, share = now, shot, min(1.0, (t - start) / fade) if fade > 0 else 1.0
        return before, now, share

    def app(self, t):
        """What the camera sees of the app."""
        cam = self.track(self.cameras, t, lambda a, b, k: tuple(p + (q - p) * k for p, q in zip(a, b)))
        before, now, share = self.screen(t)
        glide = self.glide(t) if self.glide else None
        key = (cam, before if share < 1 else None, now, round(share, 3), glide)
        if key != self.kept[0]:
            box = self.box(cam)
            picture = self.crop(now, box, glide)
            if share < 1 and before is not None and before != now:
                picture = Image.blend(self.crop(before, box, glide), picture, share)
            self.kept = (key, picture)
        return self.kept[1].copy(), self.box(cam)

    def box(self, cam):
        full_w, full_h = (v / self.shots.sharp for v in self.shots.pictures[0].size)
        x, y, w = cam
        w = min(w, full_w)
        h = w * VIEW[3] / VIEW[2]
        left = min(max(x - w / 2, 0), full_w - w)
        top = min(max(y - h / 2, 0), full_h - h)
        return left, top, w, h

    def crop(self, shot, box, glide):
        left, top, w, h = box
        picture = self.shots.pictures[shot]
        if glide is not None:
            picture = self.with_line(shot, glide)
        k = self.shots.sharp
        return picture.resize(VIEW[2:], Image.LANCZOS, (left * k, top * k, (left + w) * k, (top + h) * k), reducing_gap=3.0)

    def with_line(self, shot, offset):
        """The mail timeline, moved along: the real one, saved as one long picture."""
        x, y, w, h = (round(v * self.shots.sharp) for v in self.shots.places["scroll"][0][1])
        line = Image.open(os.path.join(self.shots.folder, f"{self.shots.film}.line-{shot:03d}.png")) if (shot not in self.lines) else self.lines[shot]
        self.lines[shot] = line
        line.load()
        picture = self.shots.pictures[shot].copy()
        start = round(offset * self.shots.sharp)
        part = line.crop((start, 0, start + w, min(h, line.height)))
        edge = np.ones((part.height, part.width), np.float32)
        soft = 30 * self.shots.sharp
        ramp = np.linspace(0, 1, soft, dtype=np.float32)
        if start > 0:
            edge[:, :soft] *= ramp
        if start + w < line.width:
            edge[:, -soft:] *= ramp[::-1]
        rgba = np.asarray(part).astype(np.float32)
        alpha = rgba[..., 3:] / 255 * edge[..., None]
        under = np.asarray(picture.crop((x, y, x + part.width, y + part.height))).astype(np.float32)
        joined = under * (1 - alpha) + rgba[..., :3] * alpha
        picture.paste(Image.fromarray(joined.astype(np.uint8)), (x, y))
        return picture

    lines = {}

    def pointer(self, frame, t, box):
        if not self.points or t < self.points[0][0]:
            return
        x, y = self.track([(0, self.points[0][1], 0)] + self.points[1:], t, lambda a, b, k: tuple(p + (q - p) * k for p, q in zip(a, b)))
        left, top, w, _ = box
        scale = VIEW[2] / w
        px, py = (x - left) * scale, (y - top) * scale
        shown = out((t - self.points[0][0]) / 0.25)
        for at, cx, cy in self.clicks:
            if at <= t < at + 0.45:
                k = (t - at) / 0.45
                r = (12 + 46 * out(k)) * Z
                ring = Image.new("RGBA", (160 * Z, 160 * Z), (0, 0, 0, 0))
                ImageDraw.Draw(ring).ellipse((80 * Z - r, 80 * Z - r, 80 * Z + r, 80 * Z + r), outline=(255, 91, 31, int(255 * (1 - k))), width=5 * Z)
                self.put(frame, ring, (cx - left) * scale - 80 * Z, (cy - top) * scale - 80 * Z)
        press = 1 - 0.16 * max((1 - abs(t - at) / 0.12 for at, *_ in self.clicks if abs(t - at) < 0.12), default=0)
        size = 50 * Z * press
        if -80 * Z < px < VIEW[2] + 40 * Z and -80 * Z < py < VIEW[3] + 40 * Z:
            self.put(frame, self.arrow(round(size)), px - 6 * Z, py - 4 * Z, shown)

    def arrow(self, size):
        key = ("arrow", size)
        if key not in self.texts:
            s = size * 4
            tile = Image.new("RGBA", (s + s // 2, s + s // 2), (0, 0, 0, 0))
            shape = [(0.12, 0.08), (0.12, 0.86), (0.31, 0.69), (0.44, 0.98), (0.58, 0.92), (0.45, 0.64), (0.71, 0.62)]
            points = [(x * s, y * s) for x, y in shape]
            shade = Image.new("RGBA", tile.size, (0, 0, 0, 0))
            ImageDraw.Draw(shade).polygon([(x + s * 0.03, y + s * 0.07) for x, y in points], fill=(0, 0, 0, 170))
            tile.alpha_composite(shade.filter(ImageFilter.GaussianBlur(s * 0.05)))
            draw = ImageDraw.Draw(tile)
            draw.polygon(points, fill="#FFFFFF")
            draw.line(points + points[:2], fill="#0A0A0B", width=max(2, round(s * 0.045)), joint="curve")
            self.texts[key] = tile.resize((tile.width // 4, tile.height // 4), Image.LANCZOS)
        return self.texts[key]

    def caption(self, frame, t):
        f = font(58)
        for start, end, words in self.captions:
            if not start <= t < end:
                continue
            leave = 1 - out((t - end + 0.2) / 0.2)
            x = VIEW[0] + 4 * Z
            self.put(frame, self.mark(20 * Z), x, 76 * Z, out((t - start) / 0.25) * leave)
            x += 42 * Z
            for i, word in enumerate(words.split(" ")):
                k = out((t - start - 0.05 * i) / 0.35)
                tile = self.text(word, f, INK)
                self.put(frame, tile, x, (50 + 22 * (1 - k)) * Z, k * leave)
                x += f.getlength(word + " ")

    def mark(self, size):
        key = ("mark", size)
        if key not in self.texts:
            tile = Image.new("RGBA", (size, size), ACCENT)
            tile.putalpha(squircle((size, size), (0, 0, size, size), size * 0.36, 255))
            self.texts[key] = tile
        return self.texts[key]

    def brand(self, frame, opacity):
        name = self.text("Project File Tracker", font(28, "Medium"), MUTED)
        x = VIEW[0] + VIEW[2] - name.width
        self.put(frame, name, x, 74 * Z, opacity)
        if "logo" not in self.texts:
            self.texts["logo"] = logo(46)
        self.put(frame, self.texts["logo"], x - 62 * Z, 68 * Z, opacity)

    def explorer(self, frame, t):
        """The card that says what happens outside the app, in File Explorer."""
        for start, end, head, old, new in self.cards:
            if not start <= t < end:
                continue
            k = out((t - start) / 0.35) * (1 - out((t - end + 0.25) / 0.25))
            frame.paste(Image.blend(frame, Image.new("RGB", frame.size, CANVAS), 0.72 * k))
            w, h = 1180 * Z, 250 * Z
            card = Image.new("RGBA", (w, h), (0, 0, 0, 0))
            card.paste(Image.new("RGBA", (w, h), LINE), (0, 0), squircle((w, h), (0, 0, w, h), 40 * Z, 255, 2))
            card.paste(Image.new("RGBA", (w, h), "#1B1B1F"), (0, 0), squircle((w, h), (2 * Z, 2 * Z, w - 4 * Z, h - 4 * Z), 38 * Z, 255, 2))
            draw = ImageDraw.Draw(card)
            draw.text((56 * Z, 44 * Z), head, font=font(30, "Medium"), fill=MUTED)
            typed = (t - start - 0.7) / max(0.2, end - start - 1.5)
            same = os.path.commonprefix([old, new])
            tail_old, tail_new = old[len(same):], new[len(same):]
            if typed < 0.3:
                tail = tail_old[:round(len(tail_old) * (1 - max(0, typed) / 0.3))]
            else:
                tail = tail_new[:round(len(tail_new) * min(1, (typed - 0.3) / 0.7))]
            f = font(44, "Medium", True)
            draw.text((56 * Z, 122 * Z), same, font=f, fill=INK)
            at = 56 * Z + f.getlength(same)
            draw.text((at, 122 * Z), tail, font=f, fill="#FFB599" if typed >= 0.3 else INK)
            if int(t * 2.4) % 2 == 0 or 0 < typed < 1:
                caret = at + f.getlength(tail) + 4 * Z
                draw.rectangle((caret, 124 * Z, caret + 4 * Z, 176 * Z), fill=ACCENT)
            self.put(frame, card, (VIEW[2] - w) / 2, (VIEW[3] - h) / 2 + 30 * Z * (1 - k), k)

    def title(self, frame, t):
        for start, end, lines in self.titles:
            if not start <= t < end:
                continue
            leave = 1 - out((t - end + 0.3) / 0.3)
            f = font(112)
            y = H / 2 - (len(lines) * 74 + 20) * Z
            at = start + 0.1
            for n, line in enumerate(lines):
                x = 160 * Z
                for i, word in enumerate(line.split(" ")):
                    k = out((t - at - 0.07 * i) / 0.45)
                    self.put(frame, self.text(word, f, INK if n == 0 else ACCENT), x, y + (n * 148 + 44 * (1 - k) - 20 * (1 - leave)) * Z, k * leave)
                    x += f.getlength(word + " ")
                at += 0.07 * len(line.split(" ")) + 0.35

    def ending(self, frame, t, start, words):
        k = out((t - start) / 0.5)
        big = self.texts.setdefault("big", logo(156))
        self.put(frame, big, 150 * Z, (290 + 30 * (1 - k)) * Z, k)
        for delay, y, words, f, colour in ((0.10, 474, words, font(96), INK), (0.22, 612, "Project File Tracker for Windows", font(46, "Medium"), INK),
                                           (0.30, 680, "Free and open source. No account. No cloud.", font(46, "Medium"), MUTED),
                                           (0.42, 806, ADDRESS, font(32, "Medium", True), ACCENT)):
            p = out((t - start - delay) / 0.5)
            self.put(frame, self.text(words, f, colour), 160 * Z, (y + 26 * (1 - p)) * Z, p)
        p = out((t - start - 0.6) / 0.5)
        self.put(frame, self.text("The real app, with made-up projects", font(26, "Medium"), FAINT), 160 * Z, 960 * Z, p)

    def frame(self, t):
        frame = self.back.copy()
        first, last = self.opens, self.closes
        if first <= t < last + 0.3:
            k = out((t - first) / 0.5) * (1 - out((t - last) / 0.3))
            app, box = self.app(min(t, last))
            self.pointer(app, t, box)
            self.explorer(app, t)
            app.paste(Image.new("RGB", app.size, LINE), (0, 0), self.rim)
            mask = self.mask
            if k < 1:
                size = round(VIEW[2] * (0.94 + 0.06 * k)), round(VIEW[3] * (0.94 + 0.06 * k))
                app, mask = app.resize(size, Image.BILINEAR), mask.resize(size, Image.BILINEAR).point(lambda a: int(a * k))
            frame.paste(app, (VIEW[0] + (VIEW[2] - app.width) // 2, VIEW[1] + (VIEW[3] - app.height) // 2), mask)
            self.brand(frame, k)
            self.caption(frame, t)
        self.title(frame, t)
        if t >= last + 0.2:
            self.ending(frame, t, last + 0.2, self.closing)
        return frame

    def speak(self):
        """The voice, as one track: every line at its time, or right after the line before it."""
        from kokoro_onnx import Kokoro
        folder, speaker = os.environ["VOICE"], os.environ.get("SPEAKER", "bm_george")
        reader = Kokoro(os.path.join(folder, "kokoro.onnx"), os.path.join(folder, "voices.bin"))
        track, free = np.zeros(0, np.float32), 0.0
        for at, words in self.voice:
            sound, rate = reader.create(words, voice=speaker, speed=1.06, lang="en-gb" if speaker[0] == "b" else "en-us")
            loud = np.flatnonzero(np.abs(sound) > 0.004)
            sound = sound[max(0, loud[0] - rate // 50):loud[-1] + rate // 12]
            at = max(at, free + 0.14)
            free = at + len(sound) / rate
            begin = round(at * rate)
            track = np.concatenate([track, np.zeros(max(0, begin + len(sound) - len(track)), np.float32)])
            track[begin:begin + len(sound)] += sound
            print(f"   {at:5.2f} to {free:5.2f}  {words}")
        self.length = max(self.length, free + 0.7)
        return track, rate

    def run(self, file):
        sound = []
        if "VOICE" in os.environ and self.voice:
            track, rate = self.speak()
            track.astype("<f4").tofile(file + ".voice")
            sound = ["-f", "f32le", "-ar", str(rate), "-ac", "1", "-i", file + ".voice", "-af", "highpass=f=70,loudnorm=I=-15:TP=-1.5:LRA=7,apad",
                     "-c:a", "aac", "-b:a", "192k", "-ar", "48000", "-ac", "2", "-shortest"]
        command = ["ffmpeg", "-loglevel", "error", "-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", str(FPS), "-i", "-", *sound,
                   "-c:v", "libx264", "-preset", "slow", "-crf", "17", "-profile:v", "high", "-level", "5.1" if Z > 1 else "4.2", "-pix_fmt", "yuv420p",
                   "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709",
                   "-vf", "scale=out_color_matrix=bt709:out_range=tv", "-movflags", "+faststart", file]
        with subprocess.Popen(command, stdin=subprocess.PIPE) as pipe:
            for n in range(round(self.length * FPS)):
                pipe.stdin.write(self.frame(n / FPS).tobytes())
            pipe.stdin.close()
            if pipe.wait() != 0:
                raise SystemExit("ffmpeg failed")
        if sound:
            os.remove(file + ".voice")
        print(f"{file}  {self.length:.1f} s  {os.path.getsize(file) / 1048576:.1f} MB")


def start(shots, lines, opens, closes, closing, length=None):
    v = Video(shots)
    v.titles.append((0, opens + 0.25, lines))
    v.opens, v.closes, v.closing = opens, closes, closing
    v.length = length or closes + 3.0
    return v


def tour(shots):
    v = start(shots, ["Projects live in folders.", "Folders hide what's late."], 2.4, 18.2, "See the whole project.")
    v.show(0, "closed")
    v.look(0, 520, 400, 1080)
    v.say(2.7, 6.7, "Your folders, as a map")
    v.point(2.9, 420, 560)
    v.click(3.5, *shots.place("node Riverside Substation Upgrade"))
    v.show(3.5, "folders")
    for i, name in enumerate(("Outputs", "Notes", "Inputs", "Emails", "Q&A")):
        v.show(3.95 + 0.36 * i, "open " + name, 0.16)
    x, y = shots.place("node Cable schedule rev C.xlsx")
    v.click(6.4, x - 40, y)
    v.show(6.4, "file")
    v.say(6.8, 10.4, "Notes stay with the file")
    v.look(6.6, 1200, 690, 640, 0.9)
    v.click(7.6, *shots.place("draft"))
    first = shots.number("type")
    count = shots.names.count("type")
    for i in range(count):
        v.show(7.8 + 1.5 * i / count, first + i, 0)
    v.click(9.7, *shots.place("add"))
    v.show(9.7, "noted")
    v.look(10.2, 720, 360, 1440, 0.7)
    v.click(11.0, *shots.place("tab Emails"))
    v.show(11.0, "mails")
    v.say(10.5, 12.7, "Mails, sent and received")
    v.look(11.2, 580, 640, 1160, 0.7)
    v.show(12.7, "tasks", 0.25)
    v.say(12.8, 14.4, "Tasks that say what's late")
    v.look(12.5, 440, 420, 880, 0.7)
    v.show(14.4, "progress", 0.25)
    v.say(14.5, 16.1, "Ahead of plan, or behind")
    v.look(14.3, 580, 372, 1120, 0.7)
    v.show(16.1, "all", 0.25)
    v.say(16.2, 18.2, "Every project at once")
    v.look(15.9, 720, 400, 1440, 0.4)
    v.look(16.8, 455, 650, 910, 0.9)
    v.point(12.3, 1500, 1000, 0.5)
    v.voice = [(0.15, "Projects live in folders. And folders hide what's late."), (4.0, "This shows your folders as a map."),
               (6.9, "Write a note, and it stays with the file."), (10.5, "Every mail, sent and received."), (12.8, "Tasks that say what's late."),
               (14.5, "Ahead of plan, or behind."), (16.3, "And every project, at once."), (18.5, "Project File Tracker. Free and open source, for Windows.")]
    return v


def rename(shots):
    v = start(shots, ["You rename a file.", "Where do your notes go?"], 2.4, 15.4, "Notes that follow the file.")
    v.show(0, "before notes")
    v.look(0, 1060, 620, 760)
    v.say(2.7, 4.7, "One note on this drawing")
    v.say(4.8, 7.6, "Rename it, outside the app")
    v.cards.append((4.8, 7.6, "In File Explorer", "Panel layout rev B.dwg", "Panel layout - approved.dwg"))
    v.show(7.3, "renamed notes", 0.05)
    v.say(7.7, 9.4, "New name. Same note.")
    v.click(9.4, *shots.place("history", 2))
    v.show(9.4, "renamed history")
    v.look(9.3, 1200, 660, 560, 0.8)
    v.say(9.6, 11.4, "And the app wrote it down")
    v.say(11.5, 13.6, "Now move it to another folder")
    v.cards.append((11.5, 13.6, "In File Explorer", "Outputs\\", "Outputs\\Issued\\"))
    v.show(13.3, "moved notes", 0.05)
    v.look(12.4, 990, 600, 900, 0.6)
    v.say(13.7, 15.4, "Still there")
    v.point(8.4, 1160, 760, 0.4)
    v.voice = [(0.15, "You rename a file. Where do your notes go?"), (2.9, "Here is one note, on a drawing."),
               (5.0, "Rename it in File Explorer, outside the app."), (7.9, "New name. Same note."), (9.8, "And the app wrote it down."),
               (11.7, "Now move it to another folder."), (13.9, "Still there."), (15.8, "Project File Tracker. Notes that follow the file.")]
    return v


def progress(shots):
    v = start(shots, ["Is the project on plan?", "One line tells you."], 2.4, 15.2, "Know before the meeting.")
    v.show(0, "start")
    v.look(0, 900, 330, 1080)
    v.say(2.7, 5.2, "Solid is done. Dashed is the plan.")
    v.look(4.8, 720, 540, 1440, 0.8)
    v.say(5.3, 9.6, "Tick a task, the line moves")
    v.point(4.9, 1000, 620)
    for i, task in enumerate(("Relay settings file", "Answer the query on spare cores", "Control wiring diagram")):
        at = 6.2 + 1.15 * i
        v.click(at, *shots.place(task))
        v.show(at, "done " + task, 0.25)
    v.click(9.9, *shots.place("reached"))
    v.show(9.9, "reached", 0.25)
    v.say(9.7, 11.9, "Milestone reached: 80%")
    v.look(10.4, 580, 372, 1120, 0.8)
    v.show(12.2, "overview", 0.25)
    v.look(12.0, 720, 420, 1440, 0.6)
    v.say(12.2, 15.2, "And nothing is late any more")
    v.look(13.0, 470, 400, 940, 1.2)
    v.point(11.0, 1500, 1000, 0.5)
    v.voice = [(0.15, "Is the project on plan? One line tells you."), (2.8, "Solid is done. Dashed is the plan."),
               (5.5, "Tick off a task, and the line moves."), (9.9, "Milestone reached. Eighty percent."), (12.5, "And nothing is late any more."),
               (15.6, "Project File Tracker. So you know, before the meeting.")]
    return v


def mails(shots):
    v = start(shots, ["Who approved revision B?", "Do not search the inbox."], 2.4, 14.8, "The mail trail, kept.")
    total = 2318 - 978
    # The timeline glides from the first mail to the last ones; the side panel follows.
    def glide(t):
        return round(total * 0.97 * ease((t - 4.6) / 5.4), 1)
    v.glide = glide
    v.show(0, 0)
    for shot in range(1, 7):
        middle = 56 + 250 * shot + 112 - 21  # where the mail is on the line
        t = next((n / 60 for n in range(60 * 4, 60 * 11) if glide(n / 60) + 560 > middle), 10.0)
        v.show(t, shot, 0.12)
    v.look(0, 580, 625, 1160)
    v.say(2.7, 5.2, "Every project mail, on one line")
    v.say(5.3, 7.7, "Sent above. Received below.")
    v.say(7.8, 10.4, "Each reply knows its mail")
    v.look(9.6, 840, 625, 1200, 1.0)
    v.say(10.5, 14.8, "There it is: 18 December")
    x = shots.places["bubble RE: Panel layout rev B - approved"][0][1]
    v.point(9.8, 700, 880)
    v.click(11.0, x[0] + 112 - total * 0.97, x[1] + 34)
    v.look(12.0, 1180, 510, 640, 1.1)
    v.voice = [(0.15, "Who approved revision B? Do not search the inbox."), (3.0, "Every project mail, on one line."),
               (5.5, "Sent above. Received below."), (8.0, "Each reply knows its mail."), (11.0, "There it is. The eighteenth of December."),
               (15.2, "Project File Tracker. The mail trail, kept.")]
    return v


def time(shots):
    v = start(shots, ["Where did the week go?", "Press start once."], 2.3, 15.0, "Your hours, written down.")
    v.show(0, "tasks")
    v.look(0, 1130, 400, 620)
    v.say(2.6, 6.0, "Start the clock on a task")
    v.point(2.9, 1200, 520)
    v.click(3.8, *shots.place("start"))
    first = shots.number("running")
    for i in range(5):
        v.show(3.85 + i, first + i, 0.05)
    v.point(4.6, 1000, 470)
    v.look(5.3, 1130, 155, 620, 0.9)
    v.say(6.1, 8.0, "It stays in sight while you work")
    v.show(8.2, "week", 0.25)
    v.look(7.7, 720, 640, 1440, 0.8)
    v.say(8.1, 10.4, "Your week, task by task")
    v.click(10.5, *shots.place("Month"))
    v.show(10.5, "month", 0.2)
    v.say(10.5, 12.4, "Your month, day by day")
    v.show(12.6, "all week", 0.25)
    v.say(12.5, 15.0, "All projects, ready for Excel")
    v.look(12.6, 720, 560, 1440, 0.8)
    v.click(14.0, *shots.place("export"), 0.7)
    v.voice = [(0.15, "Where did the week go? Press start once."), (2.9, "Start the clock on a task."),
               (6.2, "It stays in sight while you work."), (8.3, "Your week, task by task."), (10.7, "Your month, day by day."),
               (12.8, "All projects, ready for Excel."), (15.4, "Project File Tracker. Your hours, written down.")]
    return v


FILMS = {"tour": tour, "rename": rename, "progress": progress, "mails": mails, "time": time}

if __name__ == "__main__":
    source, target = sys.argv[1:3]
    os.makedirs(target, exist_ok=True)
    for film in sys.argv[3:] or FILMS:
        video = FILMS[film](Shots(source, film))
        for steps in (video.screens, video.cameras, video.points):
            steps.sort(key=lambda step: step[0])
        if os.environ.get("AT"):  # single frames, to check: AT=1.5,3 python3 tools/film.py ...
            for at in os.environ["AT"].split(","):
                video.frame(float(at)).save(os.path.join(target, f"{film}-{float(at):05.1f}.png"))
        else:
            video.run(os.path.join(target, f"{film}.mp4"))
