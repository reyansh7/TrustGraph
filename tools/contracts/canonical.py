"""Canonical JSON (RFC 8785, for the subset Trust Graph hashes) and watermark tokens.

The subset: strings, booleans, null, arrays, objects with ASCII keys, and integers
that a double holds exactly. Anything else is refused rather than guessed at.
"""

import base64
import json

_MAX_SAFE_INTEGER = 2**53 - 1


def _check(value):
    if isinstance(value, float):
        raise ValueError("numbers with a fraction are not allowed in hashed content")
    if isinstance(value, int) and not isinstance(value, bool) and abs(value) > _MAX_SAFE_INTEGER:
        raise ValueError("integer is too large to survive a JSON number")
    if isinstance(value, dict):
        for key, item in value.items():
            if not key.isascii():
                raise ValueError("object keys must be ASCII")
            _check(item)
    if isinstance(value, list):
        for item in value:
            _check(item)


def canonical_bytes(value):
    _check(value)
    text = json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"), allow_nan=False)
    return text.encode("utf-8")


def watermark_token(epoch, positions):
    data = canonical_bytes({"e": epoch, "s": positions})
    return base64.urlsafe_b64encode(data).decode("ascii").rstrip("=")
