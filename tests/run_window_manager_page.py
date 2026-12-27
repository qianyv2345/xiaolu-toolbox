"""Exercise the window manager UI with mock rows and no native service."""
from desktop_ui_build import run_page_spec

run_page_spec("Xiaolu.Desktop.WindowManagerPageSpec", also_virtual96=True)
