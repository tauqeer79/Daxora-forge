"""UAE helpers for Python steps (from the UAE data kit plugin)."""
import re

EMIRATES = {
    "dubai": "Dubai", "dxb": "Dubai", "abu dhabi": "Abu Dhabi", "abudhabi": "Abu Dhabi", "auh": "Abu Dhabi",
    "sharjah": "Sharjah", "shj": "Sharjah", "ajman": "Ajman", "umm al quwain": "Umm Al Quwain", "uaq": "Umm Al Quwain",
    "ras al khaimah": "Ras Al Khaimah", "rak": "Ras Al Khaimah", "fujairah": "Fujairah",
}


def emirate(text):
    """The emirate named in a free-text address, or None."""
    if not isinstance(text, str):
        return None
    t = text.lower()
    for key in sorted(EMIRATES, key=len, reverse=True):
        if re.search(r"\b" + re.escape(key) + r"\b", t):
            return EMIRATES[key]
    return None


def local_phone(text):
    """+971 50 123 4567 / 00971501234567 -> 0501234567."""
    if not isinstance(text, str):
        return None
    d = re.sub(r"[\s\-()]", "", text)
    if d.startswith("+971"):
        d = "0" + d[4:]
    elif d.startswith("00971"):
        d = "0" + d[5:]
    return d
