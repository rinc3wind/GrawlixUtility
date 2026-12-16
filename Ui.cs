namespace GrawlixUtility;

internal static class Ui
{
    public static bool Slovak { get; private set; }

    public static string Text(string english, string slovak) => Slovak ? slovak : english;

    public static void Apply(bool slovak)
    {
        Slovak = slovak;
        var resources = System.Windows.Application.Current.Resources;
        resources["UiBackup"] = Text("Backup and restore", "Záloha a obnovenie");
        resources["UiBackupHint"] = Text("Includes settings, layouts, web links, folders and shortcuts. The JSON file contains plain text, including your replacement text. Keep it private.",
            "Zahŕňa nastavenia, rozloženia, webové odkazy, priečinky a skratky. Súbor JSON obsahuje aj texty náhrad v čitateľnej podobe. Uchovávajte ho v súkromí.");
        resources["UiExport"] = Text("Export backup…", "Exportovať zálohu…");
        resources["UiImport"] = Text("Import backup…", "Importovať zálohu…");
        resources["UiExpandEnable"] = Text("Enable Text Expander", "Zapnúť Text Expander");
        resources["UiQuickEnable"] = Text("Enable Quick Insert", "Zapnúť rýchle vkladanie");
        resources["UiHotkeys"] = Text("Hotkeys", "Skratky");
        resources["UiManageHotkeys"] = Text("Manage hotkeys", "Správa skratiek");
        resources["UiClipboard"] = Text("Clipboard", "Schránka");
        resources["UiColors"] = Text("Colors", "Farby");
        resources["UiPickColor"] = Text("Pick screen color", "Vybrať farbu z obrazovky");
        resources["UiColorHint"] = Text("Click a pixel or press Enter to copy its HEX value. Press Esc or right-click to cancel.",
            "Kliknutím na pixel alebo stlačením Enter skopírujete HEX. Výber zrušíte klávesom Esc alebo pravým tlačidlom.");
        resources["UiRecentColors"] = Text("Recent colors", "Posledné farby");
        resources["UiColorEmpty"] = Text("Pick a color to see its values here.", "Vyberte farbu a zobrazia sa tu jej hodnoty.");
        resources["UiColorCopy"] = Text("Click a value to copy it", "Kliknutím skopírujete hodnotu");
        resources["UiClipEnable"] = Text("Keep history", "Ukladať históriu");
        resources["UiClipPopup"] = Text("Paste popup", "Okno na vloženie");
        resources["UiClipHint"] = Text("Text and images stay in memory until disabled or closed. Pins skip expiry. Exclude apps that copy passwords or other sensitive data.",
            "Text a obrázky zostávajú v pamäti do vypnutia histórie alebo ukončenia aplikácie. Pripnuté položky nevypršia. Vylúčte aplikácie, ktoré kopírujú heslá alebo citlivé údaje.");
        resources["UiClipExclude"] = Text("Excluded applications (.exe)", "Vylúčené aplikácie (.exe)");
        resources["UiClipExpiry"] = Text("Expire after", "Vymazať po");
        resources["UiClipClear"] = Text("Clear all", "Vymazať všetko");
        resources["UiSearchClips"] = Text("Search history", "Hľadať v histórii");
        resources["UiClipSnippet"] = Text("Create shortcut", "Vytvoriť skratku");
        resources["UiCopyClip"] = Text("Copy", "Kopírovať");
        resources["UiNoClips"] = Text("No matching clipboard items", "Žiadne zodpovedajúce položky");
        resources["UiHotkeyHint"] = Text("Choose global shortcuts that work while Grawlix is in the tray. Click Apply to save changes.",
            "Vyberte globálne skratky, ktoré fungujú aj na pozadí. Zmeny uložíte kliknutím na Použiť.");
        resources["UiHotkeyAction"] = Text("Enabled actions", "Povolené akcie");
        resources["UiModifiers"] = Text("Modifiers", "Modifikátory");
        resources["UiKey"] = Text("Key", "Kláves");
        resources["UiHotkeyHelp"] = Text("Use Ctrl or Alt with letters, digits and Space. Choose — for a single function key or Scroll Lock. The microphone shortcut requires microphone controls to be enabled.",
            "K písmenám, číslam a medzerníku pridajte Ctrl alebo Alt. Pre samostatný funkčný kláves alebo Scroll Lock vyberte —. Skratka mikrofónu vyžaduje zapnuté ovládanie mikrofónu.");
        resources["UiResetKeys"] = Text("Restore default keys", "Obnoviť predvolené klávesy");
        resources["UiQuickTitle"] = Text("Quick Insert", "Rýchle vkladanie");
        resources["UiQuickSearch"] = Text("Search shortcuts, text or folders", "Hľadať skratky, text alebo priečinky");
        resources["UiQuickEmpty"] = Text("No shortcuts match your search.", "Žiadne skratky nezodpovedajú hľadaniu.");
        resources["UiQuickAdd"] = Text("Add shortcuts in Grawlix → Text Expander.", "Pridajte skratky v Grawlix → Text Expander.");
        resources["UiQuickKeys"] = Text("↑ ↓  Navigate      Enter / Tab  Insert      Esc  Close", "↑ ↓  Výber      Enter / Tab  Vložiť      Esc  Zavrieť");
        resources["UiAfterSpace"] = Text("Expand only after Space", "Rozbaliť až po medzere");
        resources["UiPrefix"] = Text("Prefix", "Predpona");
        resources["UiExclude"] = Text("Excluded apps (e.g. notepad.exe, chrome.exe)", "Vynechané aplikácie (napr. notepad.exe, chrome.exe)");
        resources["UiApply"] = Text("Apply", "Použiť");
        resources["UiExpandHint"] = Text("Quick Insert searches saved shortcuts outside Grawlix, even when automatic expansion is off. Snippets are saved locally as plain text. Do not store passwords.",
            "Rýchle vkladanie vyhľadá skratky mimo Grawlixu aj pri vypnutom automatickom rozbaľovaní. Skratky sa ukladajú lokálne ako obyčajný text. Neukladajte sem heslá.");
        resources["UiNewSnippet"] = Text("＋ New shortcut", "＋ Nová skratka");
        resources["UiFolder"] = Text("Folder", "Priečinok");
        resources["UiNewFolder"] = Text("New folder", "Nový priečinok");
        resources["UiRenameFolder"] = Text("Rename folder", "Premenovať priečinok");
        resources["UiDeleteFolder"] = Text("Delete folder", "Odstrániť priečinok");
        resources["UiSnippetName"] = Text("Shortcut name (e.g. email)", "Názov skratky (napr. email)");
        resources["UiReplacement"] = Text("Replacement text", "Text náhrady");
        resources["UiVariables"] = Text("Insert today's date with {date} or the current time with {time}.",
            "Premenná {date} vloží dnešný dátum a {time} aktuálny čas.");
        resources["UiSaveSnippet"] = Text("Save shortcut", "Uložiť skratku");
        resources["UiAudioInput"] = Text("Audio input", "Zvukový vstup");
        resources["UiAudioOutput"] = Text("Audio output", "Zvukový výstup");
        resources["UiAutoHeadphones"] = Text("Switch to headphones when unmuting", "Pri zapnutí mikrofónu prepnúť na slúchadlá");
        resources["UiDefaultAudio"] = Text("Selections change Windows defaults for media and calls.", "Výber zmení predvolené zariadenia vo Windows pre médiá aj hovory.");
        resources["UiLanguage"] = Text("Language", "Jazyk");
        resources["UiAddExecutable"] = Text("＋ Add executable", "＋ Pridať aplikáciu");
        resources["UiAddLink"] = Text("＋ Add link", "＋ Pridať odkaz");
        resources["UiNewProfile"] = Text("＋ New profile", "＋ Nový profil");
        resources["UiCancel"] = Text("Cancel", "Zrušiť");
        resources["UiCloseAll"] = Text("Close all", "Zavrieť všetko");
        resources["UiDeleteProfile"] = Text("Delete profile", "Odstrániť profil");
        resources["UiDisable"] = Text("Disable controls", "Vypnúť ovládanie");
        resources["UiAutoMic"] = Text("Enable microphone controls on startup", "Pri spustení zapnúť ovládanie mikrofónu");
        resources["UiEnable"] = Text("Enable controls", "Zapnúť ovládanie");
        resources["UiLayouts"] = Text("Layouts", "Rozloženia");
        resources["UiMic"] = Text("Microphone", "Mikrofón");
        resources["UiTray"] = Text("Minimize to tray on exit", "Pri zatvorení minimalizovať do oblasti oznámení");
        resources["UiMute"] = Text("Mute", "Stlmiť");
        resources["UiRemove"] = Text("Remove", "Odstrániť");
        resources["UiRename"] = Text("Rename", "Premenovať");
        resources["UiRestore"] = Text("Restore layout", "Obnoviť rozloženie");
        resources["UiRun"] = Text("Run", "Spustiť");
        resources["UiSaveLayout"] = Text("Save current layout", "Uložiť aktuálne rozloženie");
        resources["UiChromeSelect"] = Text("Select Chrome…", "Vybrať Chrome…");
        resources["UiSound"] = Text("Sound settings", "Nastavenia zvuku");
        resources["UiStartup"] = Text("Start automatically on Windows boot", "Spúšťať automaticky pri štarte systému Windows");
        resources["UiFast"] = Text("Start sooner at sign-in using Task Scheduler", "Spustiť skôr pri prihlásení pomocou Plánovača úloh");
        resources["UiLinkHint"] = Text("Add a webpage link or drop a URL shortcut here, then click Run to open it in a detached Chrome window.", "Pridajte odkaz alebo sem presuňte internetový odkaz. Kliknutím na Spustiť otvoríte stránku v samostatnom okne prehliadača Chrome.");
        resources["UiLinks"] = Text("Add webpage links to launch them in Chrome", "Pridajte odkazy na stránky, ktoré chcete otvárať v prehliadači Chrome");
        resources["UiApps"] = Text("Applications", "Aplikácie");
        resources["UiDevices"] = Text("Checking microphone devices…", "Kontrolujem mikrofóny…");
        resources["UiChecking"] = Text("Checking microphone status…", "Kontrolujem stav mikrofónu…");
        resources["UiStartupHint"] = Text("Choose what starts when you sign in to Windows.", "Vyberte, čo sa spustí pri prihlásení do systému Windows.");
        resources["UiTrayHint"] = Text("Closing the window keeps Grawlix Utility running in the system tray.", "Po zatvorení okna zostane Grawlix Utility spustený v oblasti oznámení.");
        resources["UiDeletePrompt"] = Text("Delete profile?", "Odstrániť profil?");
        resources["UiDropHint"] = Text("Drop an app or shortcut here, or add it from disk.", "Presuňte sem aplikáciu alebo odkaz alebo ich pridajte z disku.");
        resources["UiDrop"] = Text("Drop executable files to add them", "Súbory pridáte presunutím sem");
        resources["UiEnterName"] = Text("Enter a profile name.", "Zadajte názov profilu.");
        resources["UiMicHint"] = Text("Grawlix controls the default and communications microphones together. The Scroll Lock LED lights up when either is unmuted.", "Grawlix ovláda predvolený aj komunikačný mikrofón súčasne. Kontrolka Scroll Lock svieti, keď je aspoň jeden z nich zapnutý.");
        resources["UiDisabled"] = Text("Microphone controls off.", "Ovládanie mikrofónu je vypnuté.");
        resources["UiToggle"] = Text("MICROPHONE TOGGLE", "OVLÁDANIE MIKROFÓNU");
        resources["UiMicTitle"] = Text("Toggle microphone mute", "Prepnúť stlmenie mikrofónu");
        resources["UiChromeMissing"] = Text("No Chrome executable selected", "Nie je vybratý spustiteľný súbor prehliadača Chrome");
        resources["UiProfileName"] = Text("Profile name", "Názov profilu");
        resources["UiProfile"] = Text("PROFILE", "PROFIL");
        resources["UiReady"] = Text("Ready", "Pripravené");
        resources["UiSettings"] = Text("Settings", "Nastavenia");
        resources["UiShortcutHint"] = Text("Switch to speakers", "Prepnúť na reproduktory");
        resources["UiNextStart"] = Text("This setting takes effect the next time Grawlix Utility opens.", "Zmena sa prejaví pri ďalšom spustení Grawlix Utility.");
        resources["UiWeb"] = Text("Webpages", "Webové stránky");
        resources["UiUrl"] = Text("Enter a webpage URL (e.g. https://example.com)", "Zadajte adresu stránky (napr. https://example.com)");
    }
}
