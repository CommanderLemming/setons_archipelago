"""Adds a "Supreme Client" button to the Archipelago Launcher.

The client is a separate Windows program (the C# project in client/), so the button only starts
SupComClient.exe. Based on original work by Qsfff.
"""
from worlds.LauncherComponents import Component, Type, components, launch


def run_client(*args: str) -> None:
    """Starts client/SupComClient.exe from this world's folder. tools/build_apworld.py doesn't package
    the client, so this only works if it was put there by hand; otherwise start the client directly."""
    import os 
    dir_path = os.path.dirname(os.path.realpath(__file__)) + "\\client\\SupComClient.exe"
    os.startfile(dir_path)


components.append(
    Component(
        "Supreme Client",
        func=run_client,
        # Offers this client when the player clicks their Supreme Commander slot on a room page.
        game_name="Supreme Commander",
        component_type=Type.CLIENT,
        # The Launcher passes the room address and slot name in args, but run_client doesn't forward
        # them yet, so the player still types them into the client's connect screen.
        supports_uri=True,
    )
)
