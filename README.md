# Original-Player-Model-Mod
A BepInEx mod for Gorilla Tag (PC/Steam) that replaces the current player model with the original 2022 gorilla model for all players in the lobby.

<img width="240" height="240" alt="CoolGorilla" src="https://github.com/user-attachments/assets/694b3d4c-7ac8-4cc7-9d4e-fa47f73dcdf8" />

# Features

• Restores the original 2022 gorilla mesh and textures on all players
• Works on both local and networked players
• Player colors are preserved and update in real time
• Never applies the game's newer lava / rock / skin materials to the old mesh - tagged, infected, hunted and frozen players get the old 2022 rock (`It`), lava (`infected`) and ice (`ice`) materials from the bundle instead
• Player name tags use the original 2022 two-piece Utopium font (black outline behind, fill on top) and stay in sync when a player changes their name
• Name tag rotation, position and size match the original Gorilla Tag name tag (Reference Gorilla Visual.prefab) one-to-one, for the local player and every remote player
• Name tag text size can be changed in BepInEx/config/com.yourname.ogplayermodelmod.cfg under Name tag > Scale (1 = original Gorilla Tag size)
• Body tracking (IOBT) is disabled for everyone: no gorilla, local or remote, is posed by upper-body tracking - everyone uses the normal head + hand tracking pose (can be switched back on under Body tracking > Disable for everyone in the config file)
• Single-file install: the old model, status materials and name tag fonts (the ogmodel bundle) are embedded in OgPlayerModelMod.dll, so there is no separate bundle file to copy
• Clean release build: diagnostic logging is only compiled into Debug builds
• Finger movement works using the live rig's existing bone system
• Mouth animation is disabled to preserve the original look
• Voice chat is unaffected

# Requirements

• Gorilla Tag (Steam, PC)
• BepInEx 5.4.x

# Installation

1. Install BepInEx (for example via Monke Mod Manager)
2. Drop OgPlayerModelMod.dll into Gorilla Tag/BepInEx/plugins/ - that is the whole install, the ogmodel bundle is built into the DLL

# Building from source

• The embedded bundle is OgPlayerModelMod/ogmodel.bin. If you rebuild the bundle in Unity (Assets > Build AssetBundles), copy the new ogmodel bundle over that file, then build the project (Debug or Release).

# Disclaimer
This product is not affiliated with Another Axiom Inc. or its videogames Gorilla Tag and Orion Drift and is not endorsed or otherwise sponsored by Another Axiom. Portions of the materials contained herein are property of Another Axiom. ©2021 Another Axiom Inc. 
