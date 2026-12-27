from html import escape
from pathlib import Path
from typing import Dict

TEMPLATES_DIR = Path(__file__).resolve().parent / "templates"


def esc(value: object) -> str:
    return escape("" if value is None else str(value), quote=True)


def render_template(name: str, context: Dict[str, str]) -> str:
    raw = (TEMPLATES_DIR / name).read_text(encoding="utf-8")
    for key, value in context.items():
        raw = raw.replace("{{" + key + "}}", value)
    return raw


def render_page(
    title: str,
    body_html: str,
    nav_html: str = "",
    flash_html: str = "",
) -> str:
    return render_template(
        "base.html",
        {
            "TITLE": esc(title),
            "NAV": nav_html,
            "FLASH": flash_html,
            "CONTENT": body_html,
        },
    )
