namespace FullUtilities.Modules.Antivirus.Pages;

/// <summary>Английская версия справочника «Информация о вирусах» (структура совпадает с <see cref="VirusInfoContent"/>).</summary>
public static class VirusInfoContentEn
{
    public const string Intro =
        "Malware (a \"virus\" in the broad sense) is any program that does something on your computer that you did not want: " +
        "damages or encrypts files, steals passwords and money, shows ads, spies on you, or uses your PC for someone else's purposes. " +
        "Below are the main types of threats in plain words: what they are, how to tell your PC is infected, and how to protect yourself.";

    public static readonly MalwareInfo[] Types =
    [
        new("", "Virus", "High danger", "B.Danger",
            "A program that \"attaches\" itself to other files (usually programs or documents with macros) and spreads together " +
            "with them when they are copied or opened. The name comes from biology: like a real virus, it cannot live on its own and infects a \"host\".",
            "Programs stop starting or behave strangely, files grow in size, the antivirus finds threats in many programs at once.",
            "Do not run programs from unknown sources, disable automatic macros in office documents, keep your antivirus turned on."),
        new("", "Worm", "High danger", "B.Danger",
            "A standalone program that copies itself to other computers — over the network, USB drives, e-mail or messengers — " +
            "without any human action. It can infect thousands of devices within hours.",
            "Network traffic grows a lot, the PC slows down, your friends receive strange messages with links from you.",
            "Install Windows updates regularly (they close the holes worms use), keep the firewall on, scan USB drives with an antivirus."),
        new("", "Trojan horse", "High danger", "B.Danger",
            "A program that pretends to be useful: a cracked game, an \"activator\", a crack, a player update. The user runs it " +
            "themselves, and it secretly does harmful things — installs other malware, steals data or opens access for an attacker. " +
            "The most common type of threat.",
            "After installing a \"free\" program, unknown processes appear, the browser start page changes, the antivirus complains about a download.",
            "Download programs only from official websites, do not use cracks or \"activators\", scan downloaded files before running them."),
        new("", "Ransomware", "Critical danger", "B.Danger",
            "Encrypts your personal files — photos, documents, projects — and demands a ransom for the decryption key. Even after " +
            "payment the files are often not returned. One of the most destructive threats.",
            "Files got strange extensions and do not open, a ransom note appeared on the desktop.",
            "Back up important files to a separate drive or the cloud, turn on \"Controlled folder access\" in Windows Defender, " +
            "do not open attachments from unexpected e-mails. Paying the ransom is not recommended."),
        new("", "Spyware and keyloggers", "High danger", "B.Danger",
            "Secretly collects information: what you type (passwords, card numbers), which sites you visit; takes screenshots and " +
            "sends everything to the attacker. A keylogger is a kind of spyware that records keystrokes.",
            "Accounts get hacked even though \"nobody knew\" the password, money disappears from your card, an unknown process is always running.",
            "Turn on two-factor authentication for e-mail, banking and social networks, use a password manager, run full scans regularly."),
        new("", "Password stealers", "High danger", "B.Danger",
            "Pull out passwords saved in the browser, session cookies, crypto wallet data and gaming accounts. They often spread " +
            "disguised as game cheats and \"free\" programs.",
            "Unexpected sign-ins to your accounts from other devices, password change e-mails you did not request.",
            "Do not keep important passwords only in the browser without a master password, use two-factor protection, " +
            "and after an infection change your passwords from another, clean device."),
        new("", "Backdoor and remote access trojan", "High danger", "B.Danger",
            "Creates a \"back door\" that lets an attacker control the computer remotely: run programs, copy files, turn on the camera.",
            "The cursor moves by itself, windows open, the webcam light is on although you did not turn it on.",
            "Never install remote access programs at the request of strangers (\"bank support\"), keep the firewall on, " +
            "cover the camera if you do not use it."),
        new("", "Rootkit", "Critical danger", "B.Danger",
            "Hides deep inside the system and conceals itself and other malware from the user and antiviruses. It is hard to detect with ordinary tools.",
            "The antivirus cannot start or update, system tools close by themselves.",
            "Keep Windows updated, enable Secure Boot, and if in doubt run an offline scan with Microsoft Defender Offline."),
        new("", "Botnet", "Medium danger", "B.MatchBorder",
            "An infected computer becomes part of a \"zombie\" network controlled by an attacker: it sends spam and takes part in " +
            "attacks on websites. The owner usually notices nothing.",
            "The PC is slow, the internet lags for no reason, your IP address ends up on blacklists.",
            "Update the system and your router, change the router's default password, run regular scans."),
        new("", "Hidden miner", "Medium danger", "B.MatchBorder",
            "Uses the power of your CPU and graphics card to mine cryptocurrency for the attacker. The PC wears out faster and uses more electricity.",
            "High load and loud fans while idle; the load disappears when you open Task Manager.",
            "Watch the \"PC condition\" row in FullUtilities and scan the PC if the load is constantly high."),
        new("", "Adware", "Low danger", "B.MatchBorder",
            "Shows annoying ads, replaces the search engine and browser start page, installs unwanted toolbars. More irritating " +
            "than harmful, but it can open dangerous websites.",
            "Pop-ups, ads where there were none before, searches open in an unfamiliar search engine.",
            "When installing programs choose \"Custom installation\" and uncheck extra offers, remove unknown browser extensions."),
        new("", "Potentially unwanted apps (PUA)", "Low danger", "B.MatchBorder",
            "Not quite viruses, but programs with questionable behavior: \"optimizers\" that scare you with fake errors, " +
            "bundlers that install a dozen programs along with one.",
            "Programs you did not install appeared on the PC, offers to \"buy the full version to fix 500 errors\".",
            "Turn on blocking of potentially unwanted apps in Windows Defender and remove extras in the \"App Uninstaller\" section."),
        new("", "Phishing", "High danger", "B.Danger",
            "Not a program but a scam: fake e-mails, messages and websites that look like real ones (bank, e-mail, store, " +
            "gaming platform) so that you enter your password or card details yourself.",
            "Urgency (\"your account will be blocked in an hour\"), typos in the site address, a request to enter an SMS code.",
            "Check the website address before entering a password, do not follow links from unexpected messages, never share SMS codes."),
        new("", "Exploit", "High danger", "B.Danger",
            "Uses a bug (vulnerability) in a program — browser, office suite, operating system — to get into the computer " +
            "unnoticed, sometimes just when you open a website or document.",
            "Usually invisible; the antivirus reports a blocked attack when you visit a website.",
            "Update Windows, your browser and all programs on time — updates close vulnerabilities."),
    ];

    public static readonly TipGroup[] Protection =
    [
        new("", "Basic protection",
        [
            "Keep real-time protection turned on (Windows Defender or another antivirus).",
            "Install Windows and program updates — most attacks use bugs that have already been fixed.",
            "Do not turn off the Windows firewall.",
            "Run a quick scan once a week and a full scan once a month.",
        ]),
        new("", "Downloads and programs",
        [
            "Download programs only from developers' official websites or the Microsoft Store.",
            "Do not use cracked games, cracks, keygens or \"activators\" — they are the main source of trojans.",
            "Check downloaded files and archives with \"Custom scan\" before opening them.",
            "Pay attention to the extension: \"document.pdf.exe\" is a program, not a document.",
        ]),
        new("", "Passwords and accounts",
        [
            "Use different passwords for different sites and a password manager.",
            "Turn on two-factor authentication wherever possible.",
            "Never share confirmation codes — banks and support services never ask for them.",
        ]),
        new("", "Backups",
        [
            "Keep copies of important files on an external drive or in the cloud (the 3-2-1 rule: three copies, two media, one off-site).",
            "Disconnect the backup drive after backing up — then ransomware cannot reach it.",
        ]),
        new("", "If your PC is infected",
        [
            "Disconnect the computer from the internet to stop data leaks and spreading.",
            "Run a full scan and neutralize the threats found (delete or quarantine).",
            "Change important passwords from another device that is known to be clean.",
            "If scanning does not help, run Microsoft Defender Offline or contact a specialist.",
        ]),
    ];
}
