"""vLLM logits processor that keeps CJK out of an answer when the request asks for it.

A request opts in with ``"vllm_xargs": {"cjk": "ban"}``. For such a request every
vocabulary token that would put a CJK character into the text gets ``-inf``: Han
ideographs, kana, Hangul, bopomofo, CJK punctuation and full-width forms, including
byte-level pieces of them. Requests without the argument are not touched, so the
model still writes Chinese or Japanese when the client does not ask for the ban.

The banned set is built at startup from the served model's own ``tokenizer.json``
(byte-level BPE only). Added/special tokens are never banned: chat-template markers
such as ``<｜hy_start｜>`` contain full-width characters.

Load with ``--logits-processors cjk_guard:CjkGuard`` and this file on PYTHONPATH.
Written for vLLM 0.35 (model runner V2 logits processor interface).
"""

from __future__ import annotations

import json
import logging
import os
from typing import TYPE_CHECKING

from vllm.v1.worker.gpu.sample.logits_processor import LogitsProcessor

if TYPE_CHECKING:
    import torch

    from vllm.config import VllmConfig
    from vllm.sampling_params import SamplingParams
    from vllm.v1.worker.gpu.sample.logits_processor import LogitsContext, LogitsProcRequestState

logger = logging.getLogger("vllm.cjk_guard")

ARG = "cjk"
BAN = "ban"
ALLOWED_VALUES = (BAN, "allow")

# Code point ranges that count as CJK in an answer
CJK_RANGES = (
    (0x1100, 0x11FF),  # Hangul Jamo
    (0x2E80, 0x2FDF),  # CJK radicals, Kangxi radicals
    (0x2FF0, 0x2FFF),  # ideographic description characters
    (0x3000, 0x303F),  # CJK symbols and punctuation
    (0x3040, 0x30FF),  # hiragana, katakana
    (0x3100, 0x312F),  # bopomofo
    (0x3130, 0x318F),  # Hangul compatibility jamo
    (0x3190, 0x31FF),  # kanbun, bopomofo ext, CJK strokes, katakana ext
    (0x3200, 0x33FF),  # enclosed CJK, CJK compatibility
    (0x3400, 0x4DBF),  # CJK extension A
    (0x4E00, 0x9FFF),  # CJK unified ideographs
    (0xA960, 0xA97F),  # Hangul Jamo extended A
    (0xAC00, 0xD7FF),  # Hangul syllables, Jamo extended B
    (0xF900, 0xFAFF),  # CJK compatibility ideographs
    (0xFE30, 0xFE4F),  # CJK compatibility forms
    (0xFF00, 0xFFEF),  # half-width and full-width forms
    (0x20000, 0x3FFFF),  # CJK extensions B-H, compatibility supplement
)


def is_cjk(code_point: int) -> bool:
    return any(lo <= code_point <= hi for lo, hi in CJK_RANGES)


def _bytes_to_unicode() -> dict[int, str]:
    """GPT-2 byte-level alphabet: byte -> printable character used in the vocab."""
    bs = list(range(ord("!"), ord("~") + 1)) + list(range(ord("¡"), ord("¬") + 1)) + list(range(ord("®"), ord("ÿ") + 1))
    cs = bs[:]
    n = 0
    for b in range(256):
        if b not in bs:
            bs.append(b)
            cs.append(256 + n)
            n += 1
    return dict(zip(bs, (chr(c) for c in cs)))


def _starts_cjk(lead: int, second: int | None) -> bool:
    """Whether a UTF-8 sequence cut off inside the token can only end as a CJK character."""
    if 0xE3 <= lead <= 0xE9 or 0xEB <= lead <= 0xED:
        return True  # U+3000-U+9FFF, U+B000-U+DFFF: CJK and Hangul only
    if second is None:
        return False  # EA, EF, F0 alone are shared with other scripts and emoji
    if lead == 0xEA:
        return second >= 0xB0  # U+AC00-U+AFFF Hangul
    if lead == 0xEF:
        return 0xBC <= second <= 0xBE  # U+FF00-U+FFBF full-width forms
    if lead == 0xF0:
        return 0xA0 <= second <= 0xBF  # U+20000-U+3FFFF
    return False


def bytes_put_cjk(data: bytes) -> bool:
    """Whether emitting these token bytes puts (part of) a CJK character into the text."""
    i, n = 0, len(data)
    while i < n:
        b = data[i]
        if b < 0xC0:  # ASCII or a continuation byte of a character started earlier
            i += 1
            continue
        length = 2 if b < 0xE0 else 3 if b < 0xF0 else 4
        if i + length <= n:
            try:
                ch = data[i:i + length].decode("utf-8")
            except UnicodeDecodeError:
                i += 1
                continue
            if is_cjk(ord(ch)):
                return True
            i += length
            continue
        # The character continues in the next token
        return _starts_cjk(b, data[i + 1] if i + 1 < n else None)
    return False


def banned_token_ids(tokenizer: dict) -> list[int]:
    """Ids of byte-level vocab tokens that put CJK into the text. Added tokens are skipped."""
    model = tokenizer.get("model") or {}
    decoder = tokenizer.get("decoder") or {}
    if model.get("type") != "BPE" or decoder.get("type") != "ByteLevel":
        raise ValueError(f"cjk_guard supports byte-level BPE tokenizers only, got model={model.get('type')} decoder={decoder.get('type')}")
    to_byte = {ch: b for b, ch in _bytes_to_unicode().items()}
    added = {a["id"] for a in tokenizer.get("added_tokens") or []}
    banned = []
    for token, token_id in model["vocab"].items():
        if token_id in added:
            continue
        try:
            data = bytes(to_byte[ch] for ch in token)
        except KeyError:
            continue  # not a byte-level token
        if bytes_put_cjk(data):
            banned.append(token_id)
    return sorted(banned)


def _tokenizer_json_path(vllm_config: VllmConfig) -> str:
    model_config = vllm_config.model_config
    name = model_config.tokenizer
    if os.path.isdir(name):
        return os.path.join(name, "tokenizer.json")
    from huggingface_hub import hf_hub_download

    return hf_hub_download(name, "tokenizer.json", revision=model_config.tokenizer_revision or model_config.revision)


class CjkGuard(LogitsProcessor):
    """Bans CJK tokens for requests sent with ``vllm_xargs.cjk = "ban"``."""

    def __init__(self, vllm_config: VllmConfig, req_states: LogitsProcRequestState):
        import numpy as np
        import torch

        path = _tokenizer_json_path(vllm_config)
        with open(path, encoding="utf-8") as f:
            banned = banned_token_ids(json.load(f))
        vocab_size = req_states.vocab_size
        banned = [i for i in banned if i < vocab_size]
        self._mask = torch.zeros(vocab_size, dtype=torch.bool, device=req_states.device)
        self._mask[torch.tensor(banned, dtype=torch.long, device=req_states.device)] = True
        self._enabled = np.zeros(req_states.max_num_reqs, dtype=bool)
        self._enabled_device = torch.zeros(req_states.max_num_reqs, dtype=torch.bool, device=req_states.device)
        self._dirty = False
        logger.info("cjk_guard: %d of %d tokens banned on request (%s)", len(banned), vocab_size, path)

    @classmethod
    def validate_params(cls, sampling_params: SamplingParams) -> None:
        value = (sampling_params.extra_args or {}).get(ARG)
        if value is not None and value not in ALLOWED_VALUES:
            raise ValueError(f"vllm_xargs.{ARG} must be one of {ALLOWED_VALUES}, got {value!r}")

    def add_request(self, req_idx: int, sampling_params: SamplingParams) -> bool:
        enabled = (sampling_params.extra_args or {}).get(ARG) == BAN
        if self._enabled[req_idx] != enabled:
            self._enabled[req_idx] = enabled
            self._dirty = True
        return enabled

    def apply_staged_writes(self) -> None:
        if self._dirty:
            import torch

            self._enabled_device.copy_(torch.from_numpy(self._enabled))
            self._dirty = False

    def apply(self, logits: torch.Tensor, ctx: LogitsContext) -> torch.Tensor:
        if not self._enabled[ctx.idx_mapping_np].any():
            return logits
        rows = self._enabled_device[ctx.expanded_idx_mapping]
        logits.masked_fill_(rows.unsqueeze(1) & self._mask.unsqueeze(0), float("-inf"))
        return logits
