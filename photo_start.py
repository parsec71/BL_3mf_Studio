import os
if os.environ.get("STUDIO_LANG") == "en":
    import bridge_en
else:
    import bridge
