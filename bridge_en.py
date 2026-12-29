import os, sys, time, json, ctypes as C
from ctypes import wintypes as W
from pathlib import Path
from PySide6.QtCore import QTimer, Qt
from PySide6.QtWidgets import QApplication
import qt_gui_en as gui

base=Path(sys.argv[1])
parent=int(sys.argv[2])
u=C.windll.user32
u.SetParent.argtypes=[W.HWND,W.HWND]
u.SetParent.restype=W.HWND
u.IsWindow.argtypes=[W.HWND]
u.GetClientRect.argtypes=[W.HWND,C.POINTER(W.RECT)]
u.MoveWindow.argtypes=[W.HWND,C.c_int,C.c_int,C.c_int,C.c_int,W.BOOL]
u.GetParent.argtypes=[W.HWND]
u.GetParent.restype=W.HWND
def emit(name,obj):
    tmp=base/(name+'.tmp')
    tmp.write_text(json.dumps(obj,ensure_ascii=False),encoding='utf8')
    tmp.replace(base/name)
original=gui.replace_thumbnail
original.notify=emit
def guarded(*args,**kw):
    emit('pending',True)
    try:
        for _ in range(300):
            if (base/'permit').exists():
                (base/'permit').unlink()
                break
            if (base/'deny').exists():
                (base/'deny').unlink()
                raise gui.ThreeMFError('Calculation or reading in progress. Wait for the queue.')
            time.sleep(.1)
        else:
            raise gui.ThreeMFError('Main window did not respond.')
        return original(*args,**kw)
    finally:
        emit('finished',True)
gui.replace_thumbnail=guarded
app=QApplication(sys.argv[:1])
win=gui.MainWindow()
win.setMinimumSize(0,0)
win.setWindowFlags(Qt.WindowType.FramelessWindowHint|Qt.WindowType.Tool)
hwnd=int(win.winId())
u.GetWindowLongW.argtypes=[W.HWND,C.c_int]
u.SetWindowLongW.argtypes=[W.HWND,C.c_int,C.c_long]
style=u.GetWindowLongW(hwnd,-16)
u.SetWindowLongW(hwnd,-16,(style & ~0x80000000)|0x40000000)
u.SetParent(hwnd,parent)
win.show()
last=None
def tick():
    global last
    if not u.IsWindow(parent) or (base/'close').exists():
        if not win._busy:
            app.quit()
        return
    rect=W.RECT()
    u.GetClientRect(parent,C.byref(rect))
    size=(rect.right,rect.bottom)
    if size!=last and min(size)>0:
        u.MoveWindow(hwnd,0,0,*size,True)
        last=size
    if not win._busy and (base/'select').exists():
        data=json.loads((base/'select').read_text(encoding='utf-8-sig'))
        (base/'select').unlink()
        if data[1]:
            win._select_image(data[1])
        if data[0]:
            win._select_project(data[0])
    if not win._busy and (base/'rename').exists():
        old,new=json.loads((base/'rename').read_text(encoding='utf-8-sig'))
        (base/'rename').unlink()
        if win.input_edit.text().casefold()==old.casefold():
            win._select_project(new)
timer=QTimer()
timer.timeout.connect(tick)
timer.start(160)
tick()
emit('ready',[hwnd,u.GetParent(hwnd),parent])
sys.exit(app.exec())


