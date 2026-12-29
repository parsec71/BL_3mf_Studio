from __future__ import annotations

import io
import shutil
import tempfile
import sys
import unittest
import zipfile
from pathlib import Path
from xml.etree import ElementTree as ET

from PIL import Image


PROJECT = Path(__file__).resolve().parent
if str(PROJECT) not in sys.path:
    sys.path.insert(0, str(PROJECT))

from three_mf_thumbnail import (  # noqa: E402
    THUMBNAIL_REL,
    ThreeMFError,
    analyze_3mf,
    replace_thumbnail,
)


REL_NS = "http://schemas.openxmlformats.org/package/2006/relationships"
CT_NS = "http://schemas.openxmlformats.org/package/2006/content-types"
MODEL_TYPE = "application/vnd.ms-package.3dmanufacturing-3dmodel+xml"


def png_bytes(color: tuple[int, int, int], size: tuple[int, int] = (48, 32)) -> bytes:
    buffer = io.BytesIO()
    Image.new("RGB", size, color).save(buffer, "PNG")
    return buffer.getvalue()


def jpg_bytes(color: tuple[int, int, int]) -> bytes:
    buffer = io.BytesIO()
    Image.new("RGB", (48, 32), color).save(buffer, "JPEG", quality=80)
    return buffer.getvalue()


def relationships(thumbnail: str | None = None, vendor_same: bool = False) -> bytes:
    lines = [
        '<?xml version="1.0" encoding="UTF-8"?>',
        f'<Relationships xmlns="{REL_NS}">',
        '<Relationship Target="/3D/3dmodel.model" Id="rel-model" '
        'Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel"/>',
    ]
    if thumbnail:
        lines.append(
            f'<Relationship Target="/{thumbnail}" Id="rel-thumb" Type="{THUMBNAIL_REL}"/>'
        )
        if vendor_same:
            lines.append(
                f'<Relationship Target="/{thumbnail}" Id="rel-cover" '
                'Type="http://schemas.bambulab.com/package/2021/cover-thumbnail-middle"/>'
            )
    lines.append("</Relationships>")
    return "\n".join(lines).encode("utf-8")


def content_types(include_png: bool = True, include_jpg: bool = False) -> bytes:
    defaults = [f'<Default Extension="model" ContentType="{MODEL_TYPE}"/>']
    if include_png:
        defaults.append('<Default Extension="png" ContentType="image/png"/>')
    if include_jpg:
        defaults.append('<Default Extension="jpg" ContentType="image/jpeg"/>')
    return (
        '<?xml version="1.0" encoding="UTF-8"?>\n'
        f'<Types xmlns="{CT_NS}">\n'
        + "\n".join(defaults)
        + "\n</Types>"
    ).encode("utf-8")


def make_3mf(
    path: Path,
    *,
    thumbnail: str | None = None,
    thumbnail_data: bytes | None = None,
    vendor_same: bool = False,
    include_png_type: bool = True,
    extra: dict[str, bytes] | None = None,
) -> dict[str, bytes]:
    files = {
        "[Content_Types].xml": content_types(
            include_png=include_png_type,
            include_jpg=bool(thumbnail and thumbnail.lower().endswith(".jpg")),
        ),
        "_rels/.rels": relationships(thumbnail, vendor_same),
        "3D/3dmodel.model": (
            b'<?xml version="1.0"?><model xmlns="http://schemas.microsoft.com/'
            b'3dmanufacturing/core/2015/02" unit="millimeter"><resources/><build/></model>'
        ),
        "Metadata/project_settings.config": b"layer_height=0.20\nprinter=Example\n",
    }
    if thumbnail and thumbnail_data is not None:
        files[thumbnail] = thumbnail_data
    if extra:
        files.update(extra)
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for name, data in files.items():
            zf.writestr(name, data)
    return files


class ThumbnailTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.base = Path(tempfile.mkdtemp(prefix="test-", dir=PROJECT))

    @classmethod
    def tearDownClass(cls) -> None:
        if cls.base.exists():
            shutil.rmtree(cls.base)

    def setUp(self) -> None:
        self.case = self.base / self._testMethodName
        self.case.mkdir()
        self.photo = self.case / "photo.jpg"
        self.photo.write_bytes(jpg_bytes((225, 55, 35)))

    def read_all(self, path: Path) -> dict[str, bytes]:
        with zipfile.ZipFile(path) as zf:
            return {name: zf.read(name) for name in zf.namelist()}

    def root_relationships(self, path: Path) -> list[ET.Element]:
        with zipfile.ZipFile(path) as zf:
            root = ET.fromstring(zf.read("_rels/.rels"))
        return list(root)

    def test_adds_missing_package_thumbnail(self) -> None:
        source = self.case / "no_preview.3mf"
        original = make_3mf(source, include_png_type=False)
        output = self.case / "out.3mf"
        report = replace_thumbnail(source, self.photo, output)

        self.assertEqual(report.thumbnail_path, "Metadata/thumbnail.png")
        analysis = analyze_3mf(output)
        self.assertEqual(analysis.package_thumbnail, "Metadata/thumbnail.png")
        files = self.read_all(output)
        self.assertEqual(files["Metadata/project_settings.config"], original["Metadata/project_settings.config"])
        self.assertTrue(files["Metadata/thumbnail.png"].startswith(b"\x89PNG"))
        self.assertIn(b'image/png', files["[Content_Types].xml"])

    def test_replaces_dedicated_png_without_rewriting_relationships(self) -> None:
        source = self.case / "standard.3mf"
        old_png = png_bytes((20, 80, 180))
        original = make_3mf(
            source, thumbnail="Metadata/thumbnail.png", thumbnail_data=old_png
        )
        output = self.case / "out.3mf"
        report = replace_thumbnail(source, self.photo, output)
        files = self.read_all(output)

        self.assertEqual(report.thumbnail_path, "Metadata/thumbnail.png")
        self.assertEqual(files["_rels/.rels"], original["_rels/.rels"])
        self.assertEqual(files["[Content_Types].xml"], original["[Content_Types].xml"])
        self.assertNotEqual(files["Metadata/thumbnail.png"], old_png)
        self.assertEqual(files["3D/3dmodel.model"], original["3D/3dmodel.model"])

    def test_bambu_shared_plate_is_preserved_and_isolated(self) -> None:
        source = self.case / "bambu.3mf"
        plate = png_bytes((40, 180, 80))
        plate_two = png_bytes((100, 50, 180))
        original = make_3mf(
            source,
            thumbnail="Metadata/plate_1.png",
            thumbnail_data=plate,
            vendor_same=True,
            extra={"Metadata/plate_2.png": plate_two},
        )
        output = self.case / "out.3mf"
        report = replace_thumbnail(source, self.photo, output)
        files = self.read_all(output)

        self.assertEqual(report.thumbnail_path, "Metadata/thumbnail.png")
        self.assertEqual(files["Metadata/plate_1.png"], plate)
        self.assertEqual(files["Metadata/plate_2.png"], plate_two)
        self.assertEqual(files["Metadata/project_settings.config"], original["Metadata/project_settings.config"])
        rels = self.root_relationships(output)
        official = [rel for rel in rels if rel.get("Type") == THUMBNAIL_REL]
        vendor = [rel for rel in rels if "bambulab.com" in (rel.get("Type") or "")]
        self.assertEqual(len(official), 1)
        self.assertEqual(official[0].get("Target"), "/Metadata/thumbnail.png")
        self.assertEqual(vendor[0].get("Target"), "/Metadata/plate_1.png")

    def test_jpeg_package_thumbnail_is_left_and_new_png_is_linked(self) -> None:
        source = self.case / "jpeg.3mf"
        old_jpeg = jpg_bytes((60, 90, 120))
        make_3mf(
            source,
            thumbnail="Metadata/preview.jpg",
            thumbnail_data=old_jpeg,
            include_png_type=False,
        )
        output = self.case / "out.3mf"
        report = replace_thumbnail(source, self.photo, output)
        files = self.read_all(output)

        self.assertEqual(report.thumbnail_path, "Metadata/thumbnail.png")
        self.assertEqual(files["Metadata/preview.jpg"], old_jpeg)
        self.assertEqual(analyze_3mf(output).package_thumbnail, "Metadata/thumbnail.png")

    def test_in_place_creates_byte_identical_backup(self) -> None:
        source = self.case / "original.3mf"
        make_3mf(source)
        original_bytes = source.read_bytes()
        report = replace_thumbnail(source, self.photo, in_place=True)

        self.assertIsNotNone(report.backup_path)
        assert report.backup_path is not None
        self.assertEqual(report.backup_path.read_bytes(), original_bytes)
        self.assertNotEqual(source.read_bytes(), original_bytes)
        self.assertEqual(analyze_3mf(source).package_thumbnail, "Metadata/thumbnail.png")

    def test_signed_package_is_refused(self) -> None:
        source = self.case / "signed.3mf"
        make_3mf(source, extra={"_xmlsignatures/sig1.xml": b"<Signature/>"})
        output = self.case / "out.3mf"
        with self.assertRaisesRegex(ThreeMFError, "цифровую подпись"):
            replace_thumbnail(source, self.photo, output)
        self.assertFalse(output.exists())


if __name__ == "__main__":
    unittest.main(verbosity=2)

