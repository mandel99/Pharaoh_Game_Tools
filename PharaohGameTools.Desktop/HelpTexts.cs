namespace PharaohGameTools.Desktop;

internal static class HelpTexts
{
    public const string SgTool = """
        sg3/555 Tool

        Purpose
        Browse SG3 archives, inspect image records, preview sprites and animations, replace images, and save rebuilt SG3/555 data.

        Main workflow
        1. Open one or more SG3 files from File > Open File...
        2. Select a package in the left list.
        3. Browse image entries in the middle list.
        4. Preview the selected image on the right.
        5. Use Save Image or Replace Image for the selected entry.
        6. Use Save File... or Save All... to write your changes.

        Notes
        - Click a column header to sort; Shift+click adds a secondary sort key.
        - Group and subgroup names follow the game's image group table.
        - Animate sequence plays building, water, walker and profile animations.
        - The View menu can hide common system.bmp entries.
        - Mirrored images are resolved at runtime. Batch export writes only the original non-mirrored source images.
        - Batch Export scans a folder of SG3 files and exports PNG workspaces.
        - Batch Import rebuilds SG3/555 files from those exported PNG workspaces.

        Saving behavior
        - Unsaved changes are tracked in the file list.
        - The application warns before closing when SG3 files contain unsaved changes.
        """;

    public const string TextTool = """
        Text Tool

        Purpose
        Open, view, convert, edit, and save TXT and ENG text resources.

        Main workflow
        1. Open a TXT or ENG file from File > Open File... or from the Text Tool button.
        2. Choose the text encoding from the selector under the buttons.
        3. Review or edit the text in the editor.
        4. Save the current content as TXT or ENG.

        Notes
        - Changing the selected encoding reloads the currently open source file.
        - ENG files are converted to editable text in the editor and can be written back to ENG.
        - The status label shows the detected file type and active encoding.
        - Save File... follows the currently open file type when the Text Tool tab is active.
        """;

    public const string PakTool = """
        PAK Tool

        Purpose
        Open Pharaoh mission PAK archives, inspect contained SAV entries with their map and objectives, replace entries, and rebuild the archive.

        Main workflow
        1. Open a PAK file from File > Open File... or the Open PAK button.
        2. Browse and sort entries in the list by Name, File, Offset, Size, or State.
        3. Select an entry to see its mission in the panel on the right.
        4. Extract an entry or replace it with a SAV or MAP file.
        5. Use Save PAK or Save File... to write the rebuilt archive.

        Mission panel
        - The minimap is drawn from the terrain and the buildings of the mission, in the colours of the game's minimap.
        - Objectives are the win conditions of the mission: population, housing, ratings, time limit and survival time.
        - Monuments and burial provisions are listed when the mission has them.
        - Drag the splitter between the list and the panel to resize them.

        Batch operations
        - Batch Export writes the current PAK entries as individual SAV files.
        - Batch Import matches files back by their numeric prefix.
        - Missing imported files keep the original PAK entry unchanged.
        - Extra files are ignored and reported.
        - If import errors occur, a report is shown before saving and you can choose whether to save the rebuilt PAK.

        Notes
        - Entry offsets are recalculated on save, so larger or smaller replacements are supported.
        - The application warns before closing when the loaded PAK has unsaved changes.
        """;

    public const string EmpTool = """
        EMP Tool

        Purpose
        Open the Kingdom Map file of Pharaoh (Pharaoh2.emp), inspect and edit its cities, regions, routes and map slots, and save it. The mission editor loads the Kingdom Map from this file when the map is reset.

        Main workflow
        1. Open an EMP file from File > Open File... or the Open EMP button.
        2. Choose what the list shows: the objects, the routes of one slot, or the map slots.
        3. Select a record in the list, or click a city on the map.
        4. Change its fields in the panel on the right. Every change shows on the map and in the list at once.
        5. Use Save EMP or Save File... to write the file.

        Objects
        - The file holds 200 object records: cities, region names, simple graphics and invasion points.
        - A city has a name from the game's list, a type, the side its name is written on, a route number and the cost of its route.
        - Sells and Buys list the resources the city trades: at most 14 to sell and 8 to buy.
        - Demand is none, low, medium or high for each resource. The resources the game added last have no place in the record and always get medium demand.
        - The game's map draws the objects in the order of the table and stops at the first record that is not in use. The list shows the records in front of it; All 200 records also lists the empty ones and the ones that hold leftover bytes.
        - The game's map skips an object whose kind is none of the four.

        Routes
        - Each of the 40 slots has 50 route records with a kind (land or sea), a step and up to 50 points.
        - The game keeps a record only when it looks like a stored route; it empties every other record when it loads the routes. The list shows which records it keeps.
        - Make Empty Route writes the empty route the game itself puts in such a record; it can then be given points.

        Map
        - The map shows the cities, the region names and the routes of the chosen slot.
        - The game's picture of the Kingdom Map is drawn under them when Data\Empire.sg3 is found near the file. A file from another place is drawn on a plain map.

        Saving behavior
        - Only the bytes of edited fields change; a file that was not edited is saved byte for byte.
        - The game installs Pharaoh2.emp read-only. The tool asks before it replaces a read-only file and leaves it read-only.
        - Revert Selected and Revert All take back changes that were not saved.
        - The application warns before closing when the file has unsaved changes.
        """;

    public const string BikPlayer = """
        Bik Player

        Purpose
        Open, preview, and export BIKf video files directly inside the viewer.

        Main workflow
        1. Open a BIK file from File > Open File... or the Open BIK button.
        2. Or open a folder to browse previews of every BIK file in it.
        3. Use Play/Pause to start or pause playback, and the timeline to seek.
        4. Use Stop to return to the beginning.
        5. Use Export AVI... or Export MP4... to write a converted video file.

        Notes
        - Audio playback uses the system audio output (Windows multimedia, PulseAudio/ALSA on Linux, afplay on macOS).
        - The decoder supports plain single-track BIKf videos, which matches the source runtime implementation.
        - AVI export uses MJPEG for video and uncompressed PCM for audio.
        - MP4 export uses MJPEG for video and PCM audio in an experimental MP4 layout.
        """;
}
