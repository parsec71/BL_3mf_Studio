from __future__ import annotations

import argparse
import json
import sys

from three_mf_thumbnail_en import (
    APP_NAME,
    APP_VERSION,
    PackageAnalysis,
    ThreeMFError,
    analyze_3mf,
    replace_thumbnail,
)


def run_gui(initial_3mf: str | None = None) -> None:
    from qt_gui_en import run_gui as run_qt_gui

    run_qt_gui(initial_3mf)


def _build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Replace the official OPC package thumbnail in a 3MF with a photo."
    )
    parser.add_argument("project", nargs="?", help="3MF to open in the GUI")
    parser.add_argument("--input", "-i", help="source .3mf")
    parser.add_argument("--image", help="source JPG/PNG photo")
    parser.add_argument("--output", "-o", help="output .3mf")
    parser.add_argument("--in-place", action="store_true", help="overwrite and create a backup")
    parser.add_argument("--force", action="store_true", help="replace an existing output file")
    parser.add_argument("--size", type=int, choices=(256, 512, 1024), default=512)
    parser.add_argument("--crop", action="store_true", help="fill a square by center-cropping")
    parser.add_argument("--allow-signed", action="store_true", help="allow invalidating a signature")
    parser.add_argument("--inspect", action="store_true", help="inspect --input without modifying")
    parser.add_argument("--json", action="store_true", help="print machine-readable output")
    parser.add_argument("--version", action="version", version=f"%(prog)s {APP_VERSION}")
    return parser


def _analysis_dict(analysis: PackageAnalysis) -> dict[str, object]:
    return {
        "path": str(analysis.path),
        "entries": analysis.entry_count,
        "uncompressed_size": analysis.uncompressed_size,
        "package_thumbnail": analysis.package_thumbnail,
        "package_thumbnail_relationships": analysis.package_thumbnail_relationships,
        "slicer_images": list(analysis.slicer_images),
        "signed": analysis.signed,
        "warnings": list(analysis.warnings),
    }


def _show_windowed_error(message: str) -> None:
    if sys.platform != "win32":
        return
    try:
        import ctypes

        ctypes.windll.user32.MessageBoxW(None, message, APP_NAME, 0x10)
    except (AttributeError, OSError):
        pass


def main(argv: list[str] | None = None) -> int:
    args = _build_parser().parse_args(argv)
    if not args.input:
        run_gui(args.project)
        return 0
    try:
        if args.inspect:
            result: dict[str, object] = _analysis_dict(analyze_3mf(args.input))
        else:
            if not args.image:
                raise ThreeMFError("Provide a photo using --image FILE.")
            report = replace_thumbnail(
                args.input,
                args.image,
                output_path=args.output,
                in_place=args.in_place,
                force=args.force,
                size=args.size,
                crop=args.crop,
                allow_signed=args.allow_signed,
            )
            result = {
                "output": str(report.output_path),
                "backup": str(report.backup_path) if report.backup_path else None,
                "thumbnail": report.thumbnail_path,
                "changed_parts": list(report.changed_parts),
                "preserved_parts": report.preserved_parts,
                "output_size": report.output_size,
                "warnings": list(report.warnings),
            }
        if sys.stdout is not None:
            if args.json:
                print(json.dumps(result, ensure_ascii=False, indent=2))
            else:
                for key, value in result.items():
                    print(f"{key}: {value}")
        return 0
    except ThreeMFError as exc:
        if sys.stderr is not None:
            if args.json:
                print(json.dumps({"error": str(exc)}, ensure_ascii=False), file=sys.stderr)
            else:
                print(f"Error: {exc}", file=sys.stderr)
        else:
            _show_windowed_error(str(exc))
        return 2


if __name__ == "__main__":
    raise SystemExit(main())

