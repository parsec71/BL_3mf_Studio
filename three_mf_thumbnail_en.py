from __future__ import annotations

import hashlib
import io
import os
import posixpath
import re
import shutil
import tempfile
import urllib.parse
import zipfile
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path
from typing import Iterable
from xml.etree import ElementTree as ET

from PIL import Image, ImageCms, ImageOps, UnidentifiedImageError


APP_NAME = "3MF Photo Thumbnail"
APP_VERSION = "1.1.0"

REL_NS = "http://schemas.openxmlformats.org/package/2006/relationships"
THUMBNAIL_REL = f"{REL_NS}/metadata/thumbnail"
CONTENT_TYPES_NS = "http://schemas.openxmlformats.org/package/2006/content-types"
PNG_CONTENT_TYPE = "image/png"

ROOT_RELS = "_rels/.rels"
CONTENT_TYPES = "[Content_Types].xml"

_IMAGE_EXTENSIONS = {".png", ".jpg", ".jpeg"}
_SLICER_IMAGE_RE = re.compile(
    r"(?ix)(?:^|/)metadata/(?:"
    r"plate[^/]*\d+[^/]*|"
    r".*(?:cover|pick|top|preview)[^/]*"
    r")\.(?:png|jpe?g)$"
)


class ThreeMFError(RuntimeError):
    """A user-facing validation or conversion error."""


@dataclass(frozen=True)
class PackageAnalysis:
    path: Path
    root_rels_name: str
    content_types_name: str
    entry_count: int
    uncompressed_size: int
    package_thumbnail: str | None
    package_thumbnail_bytes: bytes | None
    package_thumbnail_relationships: int
    slicer_images: tuple[str, ...]
    signed: bool
    warnings: tuple[str, ...] = ()


@dataclass(frozen=True)
class ReplacementReport:
    output_path: Path
    backup_path: Path | None
    thumbnail_path: str
    changed_parts: tuple[str, ...]
    preserved_parts: int
    output_size: int
    warnings: tuple[str, ...] = ()


def _xml_parser() -> ET.XMLParser:
    return ET.XMLParser(target=ET.TreeBuilder(insert_comments=True))


def _parse_xml(data: bytes, label: str) -> ET.Element:
    try:
        return ET.fromstring(data, parser=_xml_parser())
    except ET.ParseError as exc:
        raise ThreeMFError(f"Invalid XML «{label}»: {exc}") from exc


def _local_name(tag: object) -> str:
    if not isinstance(tag, str):
        return ""
    return tag.rsplit("}", 1)[-1]


def _serialize_xml(root: ET.Element) -> bytes:
    # Registering the standard namespace keeps the package XML readable and avoids ns0.
    if root.tag.startswith("{"):
        namespace = root.tag[1:].split("}", 1)[0]
        ET.register_namespace("", namespace)
    return ET.tostring(root, encoding="utf-8", xml_declaration=True) + b"\n"


def _find_special_name(names: set[str], required: str) -> tuple[str, str | None]:
    if required in names:
        return required, None
    matches = [name for name in names if name.casefold() == required.casefold()]
    if len(matches) == 1:
        return matches[0], f"Noncanonical OPC part name: {matches[0]}"
    if len(matches) > 1:
        raise ThreeMFError(f"Ambiguous archive part {required}.")
    raise ThreeMFError(f"Missing required 3MF part {required}.")


def _validate_member_names(infos: Iterable[zipfile.ZipInfo]) -> dict[str, zipfile.ZipInfo]:
    result: dict[str, zipfile.ZipInfo] = {}
    folded: dict[str, str] = {}
    for info in infos:
        name = info.filename
        if not name or name.startswith(("/", "\\")) or "\\" in name:
            raise ThreeMFError(f"Invalid ZIP part name: {name!r}")
        pieces = name.split("/")
        if any(piece in {".", ".."} for piece in pieces):
            raise ThreeMFError(f"Unsafe ZIP part name: {name}")
        if name in result:
            raise ThreeMFError(f"Duplicate ZIP part: {name}")
        folded_name = name.casefold()
        if folded_name in folded and folded[folded_name] != name:
            raise ThreeMFError(
                "ZIP names differ only by case: "
                f"{folded[folded_name]} and {name}"
            )
        result[name] = info
        folded[folded_name] = name
    return result


def _relationship_source_dir(rels_name: str) -> str:
    if rels_name.casefold() == ROOT_RELS.casefold():
        return ""
    directory, basename = posixpath.split(rels_name)
    if posixpath.basename(directory).casefold() != "_rels" or not basename.endswith(".rels"):
        raise ThreeMFError(f"Invalid relationship path: {rels_name}")
    parent = posixpath.dirname(directory)
    source_name = basename[:-5]
    return posixpath.dirname(posixpath.join(parent, source_name))


def _normalized_target(rels_name: str, target: str) -> str | None:
    parsed = urllib.parse.urlsplit(target)
    if parsed.scheme or parsed.netloc or parsed.query or parsed.fragment:
        return None
    raw_path = parsed.path
    if not raw_path or "\\" in raw_path:
        return None
    if raw_path.startswith("/"):
        path = raw_path[1:]
    else:
        path = posixpath.join(_relationship_source_dir(rels_name), raw_path)
    path = posixpath.normpath(path)
    if path in {"", ".", ".."} or path.startswith("../"):
        return None
    return path


def _resolve_target_member(rels_name: str, target: str, names: set[str]) -> str | None:
    normalized = _normalized_target(rels_name, target)
    if normalized is None:
        return None
    candidates = (normalized, urllib.parse.unquote(normalized))
    for candidate in candidates:
        if candidate in names:
            return candidate
    return urllib.parse.unquote(normalized)


def _relationships(root: ET.Element) -> list[ET.Element]:
    return [child for child in list(root) if _local_name(child.tag) == "Relationship"]


def _thumbnail_relationships(root: ET.Element) -> list[ET.Element]:
    return [rel for rel in _relationships(root) if rel.get("Type") == THUMBNAIL_REL]


def _read_member(zf: zipfile.ZipFile, name: str, limit: int | None = None) -> bytes:
    info = zf.getinfo(name)
    if limit is not None and info.file_size > limit:
        raise ThreeMFError(f"Part {name} exceeds the safety limit.")
    try:
        return zf.read(info)
    except (RuntimeError, zipfile.BadZipFile, OSError) as exc:
        raise ThreeMFError(f"Could not read ZIP part {name}: {exc}") from exc


def _is_signed(names: Iterable[str], root_rels: ET.Element) -> bool:
    if any(name.casefold().startswith("_xmlsignatures/") for name in names):
        return True
    return any("digital-signature" in (rel.get("Type") or "").casefold() for rel in _relationships(root_rels))


def analyze_3mf(path: str | os.PathLike[str], verify_crc: bool = True) -> PackageAnalysis:
    source = Path(path).expanduser().resolve()
    if not source.is_file():
        raise ThreeMFError(f"File not found: {source}")
    if source.suffix.casefold() != ".3mf":
        raise ThreeMFError("A .3mf file is required.")

    warnings: list[str] = []
    try:
        with zipfile.ZipFile(source, "r") as zf:
            infos = zf.infolist()
            info_map = _validate_member_names(infos)
            names = set(info_map)
            root_rels_name, warning = _find_special_name(names, ROOT_RELS)
            if warning:
                warnings.append(warning)
            content_types_name, warning = _find_special_name(names, CONTENT_TYPES)
            if warning:
                warnings.append(warning)

            if verify_crc:
                bad = zf.testzip()
                if bad:
                    raise ThreeMFError(f"ZIP part CRC error: {bad}")

            rels_root = _parse_xml(_read_member(zf, root_rels_name, 4 * 1024 * 1024), root_rels_name)
            if _local_name(rels_root.tag) != "Relationships":
                raise ThreeMFError(f"{root_rels_name} is not an OPC Relationships file.")
            content_root = _parse_xml(
                _read_member(zf, content_types_name, 4 * 1024 * 1024), content_types_name
            )
            if _local_name(content_root.tag) != "Types":
                raise ThreeMFError(f"{content_types_name} is not OPC Content Types.")

            thumbnail_rels = _thumbnail_relationships(rels_root)
            if len(thumbnail_rels) > 1:
                warnings.append(
                    "Multiple official thumbnails found. They will be consolidated on save."
                )

            package_thumbnail: str | None = None
            package_thumbnail_bytes: bytes | None = None
            for rel in thumbnail_rels:
                if (rel.get("TargetMode") or "").casefold() == "external":
                    warnings.append("External thumbnail reference will be corrected.")
                    continue
                target = rel.get("Target") or ""
                member = _resolve_target_member(root_rels_name, target, names)
                if member and member in names:
                    package_thumbnail = member
                    if Path(member).suffix.casefold() in _IMAGE_EXTENSIONS:
                        package_thumbnail_bytes = _read_member(zf, member, 64 * 1024 * 1024)
                    break
                warnings.append(f"Thumbnail points to a missing part: {target or '(empty)'}")

            slicer_images = tuple(
                sorted(
                    (
                        name
                        for name in names
                        if not name.endswith("/")
                        and Path(name).suffix.casefold() in _IMAGE_EXTENSIONS
                        and (
                            _SLICER_IMAGE_RE.search(name)
                            or (
                                name.casefold().startswith("metadata/")
                                and name != package_thumbnail
                            )
                        )
                    ),
                    key=str.casefold,
                )
            )
            return PackageAnalysis(
                path=source,
                root_rels_name=root_rels_name,
                content_types_name=content_types_name,
                entry_count=len(infos),
                uncompressed_size=sum(info.file_size for info in infos),
                package_thumbnail=package_thumbnail,
                package_thumbnail_bytes=package_thumbnail_bytes,
                package_thumbnail_relationships=len(thumbnail_rels),
                slicer_images=slicer_images,
                signed=_is_signed(names, rels_root),
                warnings=tuple(warnings),
            )
    except zipfile.BadZipFile as exc:
        raise ThreeMFError(f"Invalid ZIP/3MF: {exc}") from exc
    except OSError as exc:
        raise ThreeMFError(f"Could not open 3MF: {exc}") from exc


def image_to_png(
    image_path: str | os.PathLike[str],
    size: int = 512,
    crop: bool = False,
    background: tuple[int, int, int] = (245, 245, 245),
) -> bytes:
    source = Path(image_path).expanduser().resolve()
    if not source.is_file():
        raise ThreeMFError(f"Photo not found: {source}")
    if source.suffix.casefold() not in _IMAGE_EXTENSIONS:
        raise ThreeMFError("JPG, JPEG and PNG photos are supported.")
    if size not in {256, 512, 1024}:
        raise ThreeMFError("Thumbnail size must be 256, 512 or 1024 pixels.")

    try:
        with Image.open(source) as opened:
            opened.load()
            image = ImageOps.exif_transpose(opened)
            icc_profile = image.info.get("icc_profile")
            if icc_profile:
                try:
                    source_profile = ImageCms.ImageCmsProfile(io.BytesIO(icc_profile))
                    image = ImageCms.profileToProfile(
                        image,
                        source_profile,
                        ImageCms.createProfile("sRGB"),
                        outputMode="RGB",
                    )
                except (OSError, ValueError):
                    image = image.convert("RGB")
            else:
                if image.mode in {"RGBA", "LA"} or "transparency" in image.info:
                    rgba = image.convert("RGBA")
                    base = Image.new("RGB", rgba.size, background)
                    base.paste(rgba, mask=rgba.getchannel("A"))
                    image = base
                else:
                    image = image.convert("RGB")

            if image.mode != "RGB":
                image = image.convert("RGB")
            if crop:
                result = ImageOps.fit(image, (size, size), method=Image.Resampling.LANCZOS)
            else:
                contained = ImageOps.contain(image, (size, size), method=Image.Resampling.LANCZOS)
                result = Image.new("RGB", (size, size), background)
                result.paste(contained, ((size - contained.width) // 2, (size - contained.height) // 2))

            output = io.BytesIO()
            result.save(output, format="PNG", optimize=True, compress_level=9, dpi=(96, 96))
            return output.getvalue()
    except (UnidentifiedImageError, OSError, ValueError) as exc:
        raise ThreeMFError(f"Could not read photo: {exc}") from exc


def _all_relationship_references(
    zf: zipfile.ZipFile, names: set[str], target_member: str
) -> list[tuple[str, str, str]]:
    references: list[tuple[str, str, str]] = []
    for rels_name in sorted(
        (name for name in names if name.casefold().endswith(".rels")), key=str.casefold
    ):
        try:
            root = _parse_xml(_read_member(zf, rels_name, 4 * 1024 * 1024), rels_name)
        except ThreeMFError:
            # A malformed relationship part is already outside this tool's editing scope.
            # Root relationships are parsed separately and remain mandatory.
            if rels_name.casefold() == ROOT_RELS.casefold():
                raise
            continue
        for rel in _relationships(root):
            if (rel.get("TargetMode") or "").casefold() == "external":
                continue
            target = rel.get("Target") or ""
            resolved = _resolve_target_member(rels_name, target, names)
            if resolved == target_member:
                references.append((rels_name, rel.get("Id") or "", rel.get("Type") or ""))
    return references


def _is_slicer_image_path(name: str) -> bool:
    return bool(_SLICER_IMAGE_RE.search(name))


def _unique_thumbnail_path(names: set[str]) -> str:
    candidates = ["Metadata/thumbnail.png", "Metadata/photo_thumbnail.png"]
    candidates.extend(f"Metadata/photo_thumbnail_{index}.png" for index in range(2, 1000))
    for candidate in candidates:
        if candidate not in names:
            return candidate
    raise ThreeMFError("Could not allocate a thumbnail name.")


def _unique_relationship_id(root: ET.Element) -> str:
    used = {rel.get("Id") for rel in _relationships(root)}
    base = "rel-photo-thumbnail"
    if base not in used:
        return base
    for index in range(2, 1000):
        candidate = f"{base}-{index}"
        if candidate not in used:
            return candidate
    raise ThreeMFError("Could not allocate a thumbnail relationship ID.")


def _ensure_png_content_type(data: bytes, target: str, label: str) -> tuple[bytes, bool]:
    root = _parse_xml(data, label)
    if _local_name(root.tag) != "Types":
        raise ThreeMFError(f"{label} is not OPC Content Types.")

    defaults: list[ET.Element] = []
    override: ET.Element | None = None
    wanted_part = "/" + target.lstrip("/")
    for child in list(root):
        local = _local_name(child.tag)
        if local == "Default" and (child.get("Extension") or "").casefold() == "png":
            defaults.append(child)
        elif local == "Override" and (child.get("PartName") or "") == wanted_part:
            override = child

    if override is not None:
        if override.get("ContentType") == PNG_CONTENT_TYPE:
            return data, False
        override.set("ContentType", PNG_CONTENT_TYPE)
        return _serialize_xml(root), True

    if any(item.get("ContentType") == PNG_CONTENT_TYPE for item in defaults):
        return data, False

    namespace = root.tag[1:].split("}", 1)[0] if root.tag.startswith("{") else CONTENT_TYPES_NS
    if defaults:
        # Do not alter a possibly vendor-specific default. A narrow override is safer.
        element = ET.Element(f"{{{namespace}}}Override")
        element.set("PartName", wanted_part)
        element.set("ContentType", PNG_CONTENT_TYPE)
    else:
        element = ET.Element(f"{{{namespace}}}Default")
        element.set("Extension", "png")
        element.set("ContentType", PNG_CONTENT_TYPE)
    root.append(element)
    return _serialize_xml(root), True


def _clone_zip_info(info: zipfile.ZipInfo) -> zipfile.ZipInfo:
    clone = zipfile.ZipInfo(info.filename, date_time=info.date_time)
    clone.compress_type = info.compress_type
    clone.comment = info.comment
    clone.extra = info.extra
    clone.create_system = info.create_system
    clone.create_version = info.create_version
    clone.extract_version = info.extract_version
    clone.reserved = info.reserved
    clone.flag_bits = info.flag_bits
    clone.volume = info.volume
    clone.internal_attr = info.internal_attr
    clone.external_attr = info.external_attr
    return clone


def _new_zip_info(name: str) -> zipfile.ZipInfo:
    now = datetime.now()
    # ZIP cannot represent years before 1980 and stores seconds at two-second precision.
    info = zipfile.ZipInfo(name, date_time=(now.year, now.month, now.day, now.hour, now.minute, now.second))
    info.compress_type = zipfile.ZIP_DEFLATED
    info.create_system = 0
    info.external_attr = 0o600 << 16
    return info


def _write_streamed(
    zin: zipfile.ZipFile,
    zout: zipfile.ZipFile,
    info: zipfile.ZipInfo,
) -> str:
    digest = hashlib.sha256()
    clone = _clone_zip_info(info)
    try:
        with zin.open(info, "r") as source, zout.open(clone, "w", force_zip64=True) as destination:
            while True:
                block = source.read(1024 * 1024)
                if not block:
                    break
                digest.update(block)
                destination.write(block)
    except (NotImplementedError, RuntimeError, OSError, zipfile.BadZipFile) as exc:
        raise ThreeMFError(f"Could not save ZIP part {info.filename}: {exc}") from exc
    return digest.hexdigest()


def _hash_member(zf: zipfile.ZipFile, name: str) -> str:
    digest = hashlib.sha256()
    with zf.open(name, "r") as stream:
        while True:
            block = stream.read(1024 * 1024)
            if not block:
                break
            digest.update(block)
    return digest.hexdigest()


def _content_type_for(data: bytes, member: str, label: str) -> str | None:
    root = _parse_xml(data, label)
    part_name = "/" + member.lstrip("/")
    extension = Path(member).suffix.lstrip(".").casefold()
    default: str | None = None
    for child in list(root):
        local = _local_name(child.tag)
        if local == "Override" and child.get("PartName") == part_name:
            return child.get("ContentType")
        if local == "Default" and (child.get("Extension") or "").casefold() == extension:
            default = child.get("ContentType")
    return default


def _validate_output(
    path: Path,
    expected_names: set[str],
    unchanged_hashes: dict[str, str],
    root_rels_name: str,
    content_types_name: str,
    expected_thumbnail: str,
) -> None:
    try:
        with zipfile.ZipFile(path, "r") as zf:
            info_map = _validate_member_names(zf.infolist())
            names = set(info_map)
            if names != expected_names:
                missing = sorted(expected_names - names)
                extra = sorted(names - expected_names)
                raise ThreeMFError(
                    f"ZIP verification failed. Missing: {missing}; unexpected: {extra}"
                )
            bad = zf.testzip()
            if bad:
                raise ThreeMFError(f"CRC error after saving: {bad}")

            for name, source_hash in unchanged_hashes.items():
                if _hash_member(zf, name) != source_hash:
                    raise ThreeMFError(f"Protected part changed during packaging: {name}")

            rels_root = _parse_xml(_read_member(zf, root_rels_name), root_rels_name)
            thumbnail_rels = _thumbnail_relationships(rels_root)
            if len(thumbnail_rels) != 1:
                raise ThreeMFError("Exactly one package thumbnail relationship must remain.")
            rel = thumbnail_rels[0]
            if (rel.get("TargetMode") or "").casefold() == "external":
                raise ThreeMFError("Package thumbnail still points outside the file.")
            resolved = _resolve_target_member(root_rels_name, rel.get("Target") or "", names)
            if resolved != expected_thumbnail:
                raise ThreeMFError("Package thumbnail does not point to the new image.")

            png = _read_member(zf, expected_thumbnail)
            if not png.startswith(b"\x89PNG\r\n\x1a\n"):
                raise ThreeMFError("New thumbnail is not PNG.")
            try:
                with Image.open(io.BytesIO(png)) as image:
                    image.verify()
            except (UnidentifiedImageError, OSError) as exc:
                raise ThreeMFError(f"Invalid new thumbnail: {exc}") from exc

            content_type = _content_type_for(
                _read_member(zf, content_types_name), expected_thumbnail, content_types_name
            )
            if content_type != PNG_CONTENT_TYPE:
                raise ThreeMFError(
                    f"Wrong Content-Type for new thumbnail: {content_type or '(missing)'}"
                )
    except zipfile.BadZipFile as exc:
        raise ThreeMFError(f"Invalid output ZIP: {exc}") from exc


def _backup_name(source: Path) -> Path:
    timestamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    candidate = source.with_name(f"{source.stem}_backup_{timestamp}{source.suffix}")
    index = 2
    while candidate.exists():
        candidate = source.with_name(f"{source.stem}_backup_{timestamp}_{index}{source.suffix}")
        index += 1
    return candidate


def replace_thumbnail(
    input_path: str | os.PathLike[str],
    image_path: str | os.PathLike[str],
    output_path: str | os.PathLike[str] | None = None,
    *,
    in_place: bool = False,
    force: bool = False,
    size: int = 512,
    crop: bool = False,
    allow_signed: bool = False,
) -> ReplacementReport:
    source = Path(input_path).expanduser().resolve()
    def digest(p):
        with p.open('rb') as stream:
            return hashlib.file_digest(stream, 'sha256').hexdigest()
    before = digest(source)
    analysis = analyze_3mf(source, verify_crc=True)
    if analysis.signed and not allow_signed:
        raise ThreeMFError(
            "The 3MF is digitally signed. Editing it would invalidate the signature. "
            "File left unchanged."
        )
    if in_place and output_path is not None:
        raise ThreeMFError("Cannot overwrite and specify a separate output at the same time.")
    if in_place:
        destination = source
    elif output_path is not None:
        destination = Path(output_path).expanduser().resolve()
    else:
        destination = source.with_name(f"{source.stem}_photo{source.suffix}")
    if destination.suffix.casefold() != ".3mf":
        raise ThreeMFError("Output file must have a .3mf extension.")
    if destination == source and not in_place:
        raise ThreeMFError("Select backup mode to overwrite the original.")
    if destination.exists() and destination != source and not force:
        raise ThreeMFError(f"Output already exists: {destination}")
    destination.parent.mkdir(parents=True, exist_ok=True)

    png_bytes = image_to_png(image_path, size=size, crop=crop)
    warnings = list(analysis.warnings)
    backup_path: Path | None = None
    temp_path: Path | None = None

    try:
        with zipfile.ZipFile(source, "r") as zin:
            infos = zin.infolist()
            info_map = _validate_member_names(infos)
            names = set(info_map)
            root_rels_name = analysis.root_rels_name
            content_types_name = analysis.content_types_name
            rels_data = _read_member(zin, root_rels_name, 4 * 1024 * 1024)
            rels_root = _parse_xml(rels_data, root_rels_name)
            thumbnail_rels = _thumbnail_relationships(rels_root)

            target: str | None = None
            rels_changed = False
            if len(thumbnail_rels) == 1:
                relation = thumbnail_rels[0]
                old_target = relation.get("Target") or ""
                old_member = None
                if (relation.get("TargetMode") or "").casefold() != "external":
                    old_member = _resolve_target_member(root_rels_name, old_target, names)
                safe_to_replace = False
                if old_member and old_member in names and Path(old_member).suffix.casefold() == ".png":
                    references = _all_relationship_references(zin, names, old_member)
                    non_package_refs = [
                        ref
                        for ref in references
                        if not (
                            ref[0] == root_rels_name
                            and ref[2] == THUMBNAIL_REL
                            and ref[1] == (relation.get("Id") or "")
                        )
                    ]
                    basename = posixpath.basename(old_member).casefold()
                    in_metadata = old_member.casefold().startswith("metadata/")
                    clearly_dedicated = "thumbnail" in basename or not in_metadata
                    safe_to_replace = (
                        not non_package_refs
                        and not _is_slicer_image_path(old_member)
                        and clearly_dedicated
                    )
                if safe_to_replace:
                    target = old_member
                else:
                    target = _unique_thumbnail_path(names)
                    relation.set("Target", "/" + target)
                    relation.attrib.pop("TargetMode", None)
                    rels_changed = True
                    if old_member and old_member in names:
                        warnings.append(
                            f"Internal image {old_member} preserved. A separate thumbnail was created for Explorer."
                        )
            else:
                target = _unique_thumbnail_path(names)
                namespace = (
                    rels_root.tag[1:].split("}", 1)[0]
                    if rels_root.tag.startswith("{")
                    else REL_NS
                )
                if thumbnail_rels:
                    relation = thumbnail_rels[0]
                    relation.set("Target", "/" + target)
                    relation.attrib.pop("TargetMode", None)
                    for duplicate in thumbnail_rels[1:]:
                        rels_root.remove(duplicate)
                else:
                    relation = ET.Element(f"{{{namespace}}}Relationship")
                    relation.set("Target", "/" + target)
                    relation.set("Id", _unique_relationship_id(rels_root))
                    relation.set("Type", THUMBNAIL_REL)
                    rels_root.append(relation)
                rels_changed = True

            assert target is not None
            modified: dict[str, bytes] = {target: png_bytes}
            if rels_changed:
                modified[root_rels_name] = _serialize_xml(rels_root)

            content_data = _read_member(zin, content_types_name, 4 * 1024 * 1024)
            new_content_data, content_changed = _ensure_png_content_type(
                content_data, target, content_types_name
            )
            if content_changed:
                modified[content_types_name] = new_content_data

            expected_names = set(names)
            expected_names.add(target)
            unchanged_hashes: dict[str, str] = {}

            fd, temp_name = tempfile.mkstemp(
                prefix=f".{destination.stem}.", suffix=".tmp", dir=destination.parent
            )
            os.close(fd)
            temp_path = Path(temp_name)
            with zipfile.ZipFile(temp_path, "w", allowZip64=True) as zout:
                zout.comment = zin.comment
                for info in infos:
                    name = info.filename
                    if name in modified:
                        clone = _clone_zip_info(info)
                        zout.writestr(clone, modified[name])
                    else:
                        unchanged_hashes[name] = _write_streamed(zin, zout, info)
                if target not in names:
                    zout.writestr(_new_zip_info(target), png_bytes)

        _validate_output(
            temp_path,
            expected_names,
            unchanged_hashes,
            analysis.root_rels_name,
            analysis.content_types_name,
            target,
        )

        if digest(source) != before:
            raise ThreeMFError('Source file changed during processing.')
        after = digest(temp_path)
        if destination == source:
            backup_path = _backup_name(source)
            shutil.copy2(source, backup_path)
        if digest(source) != before:
            raise ThreeMFError('Source file changed before saving.')
        if destination != source and not force:
            os.rename(temp_path, destination)
        else:
            os.replace(temp_path, destination)
        if hasattr(replace_thumbnail, 'notify'):
            replace_thumbnail.notify('receipt',[str(source),str(destination),before,after,str(backup_path or '')])
        temp_path = None

        changed_parts = tuple(sorted(modified, key=str.casefold))
        return ReplacementReport(
            output_path=destination,
            backup_path=backup_path,
            thumbnail_path=target,
            changed_parts=changed_parts,
            preserved_parts=len(expected_names - set(modified)),
            output_size=destination.stat().st_size,
            warnings=tuple(warnings),
        )
    except zipfile.BadZipFile as exc:
        raise ThreeMFError(f"Invalid ZIP/3MF: {exc}") from exc
    except OSError as exc:
        raise ThreeMFError(f"File operation failed: {exc}") from exc
    finally:
        if temp_path is not None:
            try:
                temp_path.unlink(missing_ok=True)
            except OSError:
                pass

