# NOTICE

**LEAF for Meitou** (the Loose Ends Attachment Framework as a MeitouClient code mod)
Copyright (C) 2026 PZA

This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later
version (see `LICENSE`). Distributed WITHOUT ANY WARRANTY; see the GNU General Public License for details.

## Built on
- **LEAF** (PZA, GPLv3 or later): the engine-free cloth core (`ChainSim.h`, `GridCloth.h`, `AutoClothBones.h`, ...) is
  compiled from the LEAF repository into `leafcore`; it is not copied here.
- **MeitouClient** (VlcekM and contributors, GPL-3.0-or-later): this mod targets its code-mod API and patches it with
  Harmony. No MeitouClient code is copied into this repository; facts about it are cited by path in `docs/`.
- **Lib.Harmony** (MIT), supplied by MeitouClient at run time.

## Credits for ideas (no code taken)
- MeitouTransport (mattresspad, GPL-3.0-or-later): the in-game verifier pattern (a startup-hook DLL that checks
  bone-attached geometry per frame) that the LEAF Meitou bench follows.
