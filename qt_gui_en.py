from __future__ import annotations

import sys, re
from pathlib import Path
from typing import Callable

from PySide6.QtCore import QMimeData, QObject, QRunnable, QSize, Qt, QThreadPool, Signal, Slot
from PySide6.QtGui import QDragEnterEvent, QDragMoveEvent, QDropEvent, QImage, QPixmap
from PySide6.QtWidgets import (
    QApplication,
    QCheckBox,
    QComboBox,
    QFileDialog,
    QFrame,
    QGridLayout,
    QGroupBox,
    QHBoxLayout,
    QLabel,
    QLineEdit,
    QMainWindow,
    QMessageBox,
    QProgressBar,
    QPushButton,
    QRadioButton,
    QSizePolicy,
    QVBoxLayout,
    QWidget,
)

from three_mf_thumbnail_en import (
    APP_NAME,
    APP_VERSION,
    PackageAnalysis,
    ReplacementReport,
    ThreeMFError,
    analyze_3mf,
    image_to_png,
    replace_thumbnail,
)


def _format_size(value: int) -> str:
    size = float(value)
    for unit in ("B", "KB", "MB", "GB"):
        if size < 1024 or unit == "GB":
            return f"{size:.0f} {unit}" if unit == "B" else f"{size:.1f} {unit}"
        size /= 1024
    return f"{value} B"


class FileDropLineEdit(QLineEdit):
    file_dropped = Signal(str)

    def __init__(self, extensions: tuple[str, ...], hint: str) -> None:
        super().__init__()
        self._extensions = frozenset(extension.casefold() for extension in extensions)
        self.setAcceptDrops(True)
        self.setPlaceholderText(hint)
        self.setToolTip(hint)

    def _dropped_file(self, mime: QMimeData) -> str | None:
        if not self.isEnabled() or not mime.hasUrls():
            return None
        urls = mime.urls()
        if len(urls) != 1 or not urls[0].isLocalFile():
            return None
        path = Path(urls[0].toLocalFile())
        if path.suffix.casefold() not in self._extensions or not path.is_file():
            return None
        return str(path)

    def dragEnterEvent(self, event: QDragEnterEvent) -> None:
        if self._dropped_file(event.mimeData()) is not None:
            event.setDropAction(Qt.DropAction.CopyAction)
            event.accept()
        else:
            event.ignore()

    def dragMoveEvent(self, event: QDragMoveEvent) -> None:
        if self._dropped_file(event.mimeData()) is not None:
            event.setDropAction(Qt.DropAction.CopyAction)
            event.accept()
        else:
            event.ignore()

    def dropEvent(self, event: QDropEvent) -> None:
        filename = self._dropped_file(event.mimeData())
        if filename is None:
            event.ignore()
            return
        self.setText(filename)
        event.setDropAction(Qt.DropAction.CopyAction)
        event.accept()
        self.file_dropped.emit(filename)


class WorkerSignals(QObject):
    completed = Signal(object)
    failed = Signal(str)


class Worker(QRunnable):
    def __init__(self, operation: Callable[[], object]) -> None:
        super().__init__()
        self.operation = operation
        self.signals = WorkerSignals()

    @Slot()
    def run(self) -> None:
        try:
            value = self.operation()
        except ThreeMFError as exc:
            self.signals.failed.emit(str(exc))
        except Exception as exc:
            self.signals.failed.emit(f"Unexpected error: {exc}")
        else:
            self.signals.completed.emit(value)


class PreviewLabel(QLabel):
    def __init__(self, placeholder: str) -> None:
        super().__init__(placeholder)
        self.setAlignment(Qt.AlignmentFlag.AlignCenter)
        self.setFrameShape(QFrame.Shape.StyledPanel)
        self.setMinimumSize(QSize(280, 220))
        self.setSizePolicy(QSizePolicy.Policy.Expanding, QSizePolicy.Policy.Expanding)
        self._source: QPixmap | None = None

    def set_png(self, data: bytes) -> bool:
        image = QImage.fromData(data)
        if image.isNull():
            self.clear_image("Could not display image")
            return False
        self._source = QPixmap.fromImage(image)
        self.setText("")
        self._rescale()
        return True

    def clear_image(self, text: str) -> None:
        self._source = None
        self.setPixmap(QPixmap())
        self.setText(text)

    def resizeEvent(self, event) -> None:  # type: ignore[no-untyped-def]
        super().resizeEvent(event)
        self._rescale()

    def _rescale(self) -> None:
        if self._source is None:
            return
        available = self.size() - QSize(20, 20)
        self.setPixmap(
            self._source.scaled(
                available,
                Qt.AspectRatioMode.KeepAspectRatio,
                Qt.TransformationMode.SmoothTransformation,
            )
        )


class MainWindow(QMainWindow):
    def __init__(self, initial_3mf: str | None = None) -> None:
        super().__init__()
        self.setWindowTitle(f"{APP_NAME} {APP_VERSION}")
        self.resize(1000, 780)
        self.setMinimumSize(860, 680)
        self.analysis: PackageAnalysis | None = None
        self._busy = False
        self._workers: set[Worker] = set()

        self._build_ui()
        if initial_3mf:
            self._select_project(str(Path(initial_3mf).resolve()))

    def _build_ui(self) -> None:
        central = QWidget()
        self.setCentralWidget(central)
        outer = QVBoxLayout(central)
        outer.setContentsMargins(20, 18, 20, 18)
        outer.setSpacing(12)

        title = QLabel("Use a photo as the 3MF thumbnail")
        title.setObjectName("title")
        outer.addWidget(title)
        subtitle = QLabel(
            "Changes only the official OPC package thumbnail for Explorer. "
            "Preserves Orca/Bambu plate images and project settings."
        )
        subtitle.setObjectName("muted")
        subtitle.setWordWrap(True)
        outer.addWidget(subtitle)

        files = QGroupBox("Files")
        file_grid = QGridLayout(files)
        file_grid.addWidget(QLabel("3MF project:"), 0, 0)
        self.input_edit = FileDropLineEdit(
            (".3mf",), "Drop one .3mf file here"
        )
        self.input_edit.file_dropped.connect(self._select_project)
        file_grid.addWidget(self.input_edit, 0, 1)
        self.input_button = QPushButton("Browse…")
        self.input_button.clicked.connect(self._choose_3mf)
        file_grid.addWidget(self.input_button, 0, 2)

        file_grid.addWidget(QLabel("JPG/PNG photo:"), 1, 0)
        self.image_edit = FileDropLineEdit(
            (".jpg", ".jpeg", ".png"), "Drop one JPG or PNG photo here"
        )
        self.image_edit.file_dropped.connect(self._select_image)
        file_grid.addWidget(self.image_edit, 1, 1)
        self.image_button = QPushButton("Browse…")
        self.image_button.clicked.connect(self._choose_image)
        file_grid.addWidget(self.image_button, 1, 2)
        outer.addWidget(files)

        option_row = QHBoxLayout()
        saving = QGroupBox("Save options")
        saving_grid = QGridLayout(saving)
        self.save_as_radio = QRadioButton("Save as a new 3MF")
        self.save_as_radio.setChecked(True)
        self.save_as_radio.toggled.connect(self._mode_changed)
        saving_grid.addWidget(self.save_as_radio, 0, 0, 1, 3)
        self.in_place_radio = QRadioButton(
            "Overwrite original with automatic backup"
        )
        self.in_place_radio.toggled.connect(self._mode_changed)
        saving_grid.addWidget(self.in_place_radio, 1, 0, 1, 3)
        self.output_label = QLabel("New file:")
        saving_grid.addWidget(self.output_label, 2, 0)
        self.output_edit = QLineEdit()
        saving_grid.addWidget(self.output_edit, 2, 1)
        self.output_button = QPushButton("…")
        self.output_button.setMaximumWidth(44)
        self.output_button.clicked.connect(self._choose_output)
        saving_grid.addWidget(self.output_button, 2, 2)
        option_row.addWidget(saving, 3)

        png_box = QGroupBox("PNG")
        png_grid = QGridLayout(png_box)
        png_grid.addWidget(QLabel("Size:"), 0, 0)
        self.size_combo = QComboBox()
        self.size_combo.addItems(["256", "512", "1024"])
        self.size_combo.setCurrentText("512")
        self.size_combo.currentTextChanged.connect(self._refresh_new_preview)
        png_grid.addWidget(self.size_combo, 0, 1)
        png_grid.addWidget(QLabel("px"), 0, 2)
        self.crop_check = QCheckBox("Crop to fill square")
        self.crop_check.toggled.connect(self._refresh_new_preview)
        png_grid.addWidget(self.crop_check, 1, 0, 1, 3)
        hint = QLabel("When unchecked, fit the full photo on a light background.")
        hint.setObjectName("muted")
        hint.setWordWrap(True)
        png_grid.addWidget(hint, 2, 0, 1, 3)
        option_row.addWidget(png_box, 2)
        outer.addLayout(option_row)

        preview_box = QGroupBox("Preview")
        preview_grid = QGridLayout(preview_box)
        self.old_caption = QLabel("Current package thumbnail")
        self.old_caption.setAlignment(Qt.AlignmentFlag.AlignCenter)
        preview_grid.addWidget(self.old_caption, 0, 0)
        self.new_caption = QLabel("New thumbnail")
        self.new_caption.setAlignment(Qt.AlignmentFlag.AlignCenter)
        preview_grid.addWidget(self.new_caption, 0, 1)
        self.old_preview = PreviewLabel("No data")
        preview_grid.addWidget(self.old_preview, 1, 0)
        self.new_preview = PreviewLabel("Select a photo")
        preview_grid.addWidget(self.new_preview, 1, 1)
        preview_grid.setColumnStretch(0, 1)
        preview_grid.setColumnStretch(1, 1)
        preview_grid.setRowStretch(1, 1)
        outer.addWidget(preview_box, 1)

        self.info_label = QLabel("3MF has not been checked yet.")
        self.info_label.setWordWrap(True)
        self.info_label.setObjectName("info")
        outer.addWidget(self.info_label)

        footer = QHBoxLayout()
        self.status_label = QLabel("Select a 3MF and a photo of the finished print.")
        self.status_label.setObjectName("muted")
        footer.addWidget(self.status_label, 1)
        self.progress = QProgressBar()
        self.progress.setRange(0, 0)
        self.progress.setMaximumWidth(140)
        self.progress.hide()
        footer.addWidget(self.progress)
        self.analyze_button = QPushButton("Check 3MF")
        self.analyze_button.clicked.connect(self._analyze)
        footer.addWidget(self.analyze_button)
        self.save_button = QPushButton("Create 3MF")
        self.save_button.setObjectName("primary")
        self.save_button.clicked.connect(self._save)
        footer.addWidget(self.save_button)
        outer.addLayout(footer)

        self.setStyleSheet(
            """
            QWidget { font-family: "Segoe UI"; font-size: 10pt; }
            QLabel#title { font-size: 18pt; font-weight: 600; }
            QLabel#muted { color: #5b6470; }
            QLabel#info { color: #313a46; }
            QGroupBox { font-weight: 600; margin-top: 8px; }
            QGroupBox::title { subcontrol-origin: margin; left: 10px; padding: 0 4px; }
            QPushButton { min-height: 27px; padding: 1px 10px; }
            QPushButton#primary { font-weight: 600; min-width: 120px; }
            QLineEdit, QComboBox { min-height: 26px; }
            """
        )

    def _choose_3mf(self) -> None:
        filename, _ = QFileDialog.getOpenFileName(
            self, "Select an existing 3MF", "", "3MF project (*.3mf);;All files (*.*)"
        )
        if filename:
            self._select_project(filename)

    def _choose_image(self) -> None:
        filename, _ = QFileDialog.getOpenFileName(
            self,
            "Select a photo of the finished print",
            "",
            "JPG/PNG photo (*.jpg *.jpeg *.png);;All files (*.*)",
        )
        if filename:
            self._select_image(filename)

    def _select_project(self, filename: str) -> None:
        self.input_edit.setText(filename)
        self._set_default_output()
        self._analyze()

    def _select_image(self, filename: str) -> None:
        self.image_edit.setText(filename)
        self._refresh_new_preview()

    def _choose_output(self) -> None:
        current = self.output_edit.text().strip()
        filename, _ = QFileDialog.getSaveFileName(
            self, "Save new 3MF", current, "3MF project (*.3mf)"
        )
        if filename:
            if not filename.casefold().endswith(".3mf"):
                filename += ".3mf"
            self.output_edit.setText(filename)

    def _set_default_output(self) -> None:
        raw = self.input_edit.text().strip()
        if raw:
            path = Path(raw)
            match = re.search(r"((?: \[PT[-~]\d+h\d{2}m(?:\d{2}s)?\])*)(\.gcode)?\.3mf$",path.name,re.I)
            if match:
                self.output_edit.setText(str(path.with_name(path.name[:match.start()]+"_photo"+match.group())))

    def _mode_changed(self) -> None:
        enabled = self.save_as_radio.isChecked() and not self._busy
        self.output_label.setEnabled(enabled)
        self.output_edit.setEnabled(enabled)
        self.output_button.setEnabled(enabled)

    def _set_busy(self, busy: bool, status: str | None = None) -> None:
        self._busy = busy
        for widget in (
            self.input_edit,
            self.image_edit,
            self.input_button,
            self.image_button,
            self.analyze_button,
            self.save_button,
            self.save_as_radio,
            self.in_place_radio,
            self.size_combo,
            self.crop_check,
        ):
            widget.setEnabled(not busy)
        self.progress.setVisible(busy)
        self._mode_changed()
        if status:
            self.status_label.setText(status)

    def _start_work(
        self,
        status: str,
        operation: Callable[[], object],
        completed: Callable[[object], None],
    ) -> None:
        if self._busy:
            return
        self._set_busy(True, status)
        worker = Worker(operation)
        self._workers.add(worker)

        def cleanup() -> None:
            self._workers.discard(worker)

        def success(value: object) -> None:
            cleanup()
            self._set_busy(False)
            completed(value)

        def failure(message: str) -> None:
            cleanup()
            self._set_busy(False, "Operation failed.")
            self.status_label.setText(message)

        worker.signals.completed.connect(success)
        worker.signals.failed.connect(failure)
        QThreadPool.globalInstance().start(worker)

    def _refresh_new_preview(self, *_args) -> None:  # type: ignore[no-untyped-def]
        raw = self.image_edit.text().strip()
        if not raw:
            self.new_preview.clear_image("Select a photo")
            return
        try:
            png = image_to_png(
                raw,
                size=int(self.size_combo.currentText()),
                crop=self.crop_check.isChecked(),
            )
            self.new_preview.set_png(png)
            mode = "cropped" if self.crop_check.isChecked() else "full"
            size = self.size_combo.currentText()
            self.new_caption.setText(f"New: {size}×{size}, {mode}")
            self.status_label.setText("Photo converted to sRGB PNG.")
        except ThreeMFError as exc:
            self.new_preview.clear_image("Could not open photo")
            self.status_label.setText(str(exc))

    def _analyze(self) -> None:
        raw = self.input_edit.text().strip()
        if not raw:
            self.status_label.setText("Select a 3MF first.")
            return
        self._start_work(
            "Checking ZIP/OPC structure and CRC…",
            lambda: analyze_3mf(raw, verify_crc=True),
            self._analysis_ready,
        )

    def _analysis_ready(self, value: object) -> None:
        analysis = value
        assert isinstance(analysis, PackageAnalysis)
        self.analysis = analysis
        if analysis.package_thumbnail_bytes:
            if self.old_preview.set_png(analysis.package_thumbnail_bytes):
                self.old_caption.setText(
                    f"Current: {analysis.package_thumbnail or 'package thumbnail'}"
                )
        else:
            self.old_preview.clear_image("No official thumbnail")
            self.old_caption.setText("Current package thumbnail")
        package_text = analysis.package_thumbnail or "no"
        slicer_text = (
            f"{len(analysis.slicer_images)} (will remain unchanged)"
            if analysis.slicer_images
            else "none found"
        )
        signed = "yes" if analysis.signed else "no"
        warning_text = " " + " ".join(analysis.warnings) if analysis.warnings else ""
        self.info_label.setText(
            f"Valid ZIP: {analysis.entry_count} parts, unpacked size "
            f"{_format_size(analysis.uncompressed_size)}. Package thumbnail: {package_text}. "
            f"Plate/slicer images: {slicer_text}. Digital signature: {signed}.{warning_text}"
        )
        self.status_label.setText("3MF verified. Ready to create a new file.")

    def _save(self) -> None:
        source = self.input_edit.text().strip()
        photo = self.image_edit.text().strip()
        if not source or not photo:
            self.status_label.setText("Select both a 3MF and a photo.")
            return
        in_place = self.in_place_radio.isChecked()
        output = None if in_place else self.output_edit.text().strip()
        if not in_place and not output:
            self._set_default_output()
            output = self.output_edit.text().strip()
        force = False
        if output and Path(output).exists():
            answer = QMessageBox.question(
                self,
                APP_NAME,
                "Output already exists. Replace it?",
                QMessageBox.StandardButton.Yes | QMessageBox.StandardButton.No,
                QMessageBox.StandardButton.No,
            )
            if answer != QMessageBox.StandardButton.Yes:
                return
            force = True
        if in_place:
            answer = QMessageBox.question(
                self,
                APP_NAME,
                "The original will be replaced after full ZIP validation. A backup of the "
                "original 3MF will be created alongside it. Continue?",
                QMessageBox.StandardButton.Yes | QMessageBox.StandardButton.No,
                QMessageBox.StandardButton.No,
            )
            if answer != QMessageBox.StandardButton.Yes:
                return

        self._start_work(
            "Creating PNG, repacking and validating each part…",
            lambda: replace_thumbnail(
                source,
                photo,
                output_path=output,
                in_place=in_place,
                force=force,
                size=int(self.size_combo.currentText()),
                crop=self.crop_check.isChecked(),
            ),
            self._save_ready,
        )

    def _save_ready(self, value: object) -> None:
        report = value
        assert isinstance(report, ReplacementReport)
        details = [
            f"Saved: {report.output_path}",
            f"Thumbnail: /{report.thumbnail_path}",
            f"Parts preserved: {report.preserved_parts}",
            f"File size: {_format_size(report.output_size)}",
        ]
        if report.backup_path:
            details.append(f"Backup: {report.backup_path}")
        if report.warnings:
            details.extend(report.warnings)
        self.status_label.setText("New 3MF created and verified.")
        self.status_label.setText("\n".join(details))


def run_gui(initial_3mf: str | None = None) -> None:
    app = QApplication.instance()
    owns_app = app is None
    if app is None:
        app = QApplication(sys.argv)
    assert app is not None
    app.setApplicationName(APP_NAME)
    app.setApplicationVersion(APP_VERSION)
    window = MainWindow(initial_3mf)
    window.show()
    if owns_app:
        raise SystemExit(app.exec())


