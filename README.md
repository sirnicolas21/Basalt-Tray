# BasaltTray

![Version](https://img.shields.io/badge/version-0.0.0.5-blue)
![.NET](https://img.shields.io/badge/.NET-11-512BD4)
![UI](https://img.shields.io/badge/UI-WPF-green)
![Platform](https://img.shields.io/badge/platform-Windows%2011-lightgrey)
![Languages](https://img.shields.io/badge/languages-English%20%7C%20%CE%95%CE%BB%CE%BB%CE%B7%CE%BD%CE%B9%CE%BA%CE%AC-orange)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

A Windows tray program that runs [Basalt](https://github.com/jesdga95/basalt), a local LLM server, and looks after it: it installs Basalt and its model when they are missing, keeps both up to date, starts and stops the server, and shows what the server is doing.

BasaltTray is one file, `BasaltTray.exe`. The folder it is in is its *Basalt folder*: Basalt, the model and all settings are kept there. Only [in Program Files](#basalt-as-a-windows-service), where a Windows service belongs, the settings are in your user folder. In Windows itself it changes three things, each only when you ask for it: its entry for starting with Windows, the firewall rule for network sharing, and the Windows service.

**[Download BasaltTray.exe](https://github.com/sirnicolas21/Basalt-Tray/releases)**, then see [First start in a new folder](#first-start-in-a-new-folder). It is not code-signed, so Windows SmartScreen may warn about it the first time.

## What it does

- **Installs Basalt** from its GitHub releases into `versions\`, after asking. It checks the download against the published SHA-256, and downloads [uv](https://github.com/astral-sh/uv) too when the PC has none.
- **Updates Basalt** when it starts or when asked, and can go back to the previous version. Basalt keeps running while an update downloads. An update that fails its own check is not put to use, and a new version that does not start is left again by itself and skipped until a newer one is out.
- **Updates itself:** it says when a newer BasaltTray is out, and replaces its own file after a click, or by itself when it starts. A new version that does not start is swapped back. See [Updates of BasaltTray](#updates-of-basalttray).
- **Downloads the model** from Hugging Face, after asking. An interrupted download goes on from where it stopped, and the file is checked against the published SHA-256.
- **Runs the server** without a window, writes its output to `logs\basalt.log`, and ends it when the tray exits. Or [as a Windows service](#basalt-as-a-windows-service), which starts with the PC and goes on when the tray exits.
- **Models window:** every file of every model that Basalt can run, in one list, with its size on Hugging Face and whether it is in the folder. Download, stop and continue, with speed and time left. Switch Basalt to another file, delete one, or list the files of any other Hugging Face repository.
- **Servers window:** follow the Basalt of another PC in place of this one's. Every server on the list is shown live with its state, model and speed, the selected one also with its GPU memory, load, power draw and temperature, and its expert map. The tray menu and the overlay work on the one that is followed.
- **Quick ask:** a shortcut opens a small window over any program and asks Basalt about the selected text, a picture, or anything else, and extracts the text from a picture. It can have several bots, such as one that only translates, each with its own instructions, shortcut and [Hindsight](https://github.com/vectorize-io/hindsight) memory bank. With a [SearXNG](https://github.com/searxng/searxng) server the model can search the web for its answer.
- **Terminal bot:** one of Quick ask's bots has a real terminal beside it, with Windows PowerShell or Command Prompt. It writes the commands, a click puts one at the prompt, and you run it with Enter. Of what the terminal shows, it sees only what you give it. See [Terminal bot](#terminal-bot).
- **Voice input:** hold a shortcut, speak, and let go: what you said is the question. Basalt cannot take speech, so the tray downloads [whisper.cpp](https://github.com/ggml-org/whisper.cpp) and a speech model into its own folder, after asking, and runs it only while you talk. Or a speech server on another PC does it. See [Voice input](#voice-input).
- **A voice:** the answer to a spoken question is read aloud, sentence by sentence while it is still written, by [Kokoro](https://huggingface.co/hexgrad/Kokoro-82M) through [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx), downloaded into the tray's own folder after asking. It has a name, Honey unless you give it another. What you say to it goes into one conversation that stays, with no window: a note by the mouse shows the sentence that it says, and the word that it is at. See [Spoken answers](#spoken-answers) and [The Voice chat](#the-voice-chat).
- **Screenshots:** PrintScreen makes the screen stand still. You drag over a part of it, draw on it if you like, and copy it to the clipboard, save it as a PNG file, or have a bot explain it. Nothing is uploaded. See [Screenshots](#screenshots).
- **Tray menu:** start, stop, restart, free the GPU, pause, open the web page, show the log, copy the API key, start with Windows.
- **Overlay:** a small panel, or a bar docked to the top or bottom of a monitor like the taskbar. It shows the state, tokens per second, requests, memory and, on the two-line bar, the expert map.
- **About:** who made it, the versions, and links to the projects.
- **Settings window:** the model, the server's options, network sharing, language and theme. The model is picked from the list that Basalt ships of the models it can run; a pick sets the KV cache, context and image options that Basalt recommends for it. Under it the window says whether the file is in the folder already or how much there is to download.
- **New folder:** the settings window opens by itself in a folder that was never set up, and can copy the settings of another Basalt folder.
- **English and Greek**, and a **light and a dark look**. Both follow Windows unless one is chosen, and a change shows without a restart.

## Guide

### Tray icon and menu

![The tray menu](pics/tray-menu.png)

The icon is Basalt's own, or BasaltTray's honeycomb until Basalt is installed, with a dot for the state: grey when stopped, yellow while starting, installing or downloading, blue when ready with the GPU free, green with the model on the GPU, purple when paused. A double-click opens Basalt's web page. The two grey lines at the top of the menu are the installed Basalt version and the state. While [another PC's Basalt is followed](#servers), the first line names that server instead.

| Entry | What it does |
| --- | --- |
| **Open web page** | Opens Basalt's own chat page in the browser. |
| **Quick ask…** | Opens Quick ask with the first bot. The entry shows its shortcut. See below. |
| **Voice chat…** | Opens the conversation with the bot that you speak to, which stays while BasaltTray runs. See [The Voice chat](#the-voice-chat). |
| **Screenshot** | Takes a screenshot, as its shortcut does, which the entry shows. See [Screenshots](#screenshots). |
| **Copy API key** | Shown when network sharing is on. Other devices need the key. While another PC is followed, it copies the key that is kept for that server. |
| **Show log** | Opens `logs\basalt.log`, the server's output since its last start. |
| **Free GPU now** | Unloads the model. The server stays up and loads it again at the next request. |
| **Pause (keep GPU free)** | Unloads the model and keeps it unloaded until the pause is lifted. |
| **Overlay** | Where and how the overlay is shown. See below. |
| **Honey** | The overlay's bar as a round honeycomb that floats over the other windows. See [below](#honey). |
| **Stop / Start**, **Restart** | The server. While an install or download runs, this entry is **Cancel**. |
| **Servers…** | The servers window: this PC's Basalt and those on other PCs, and the servers for memory and web search. |
| **Models…** | The models window. Always about this PC's own Basalt. |
| **Bots…** | The [bots of Quick ask](#quick-ask): their instructions, shortcuts and memory. |
| **Settings…** | The settings window. Always about this PC's own Basalt. |
| **Start with Windows** | Starts BasaltTray when you sign in. |
| **Run Basalt as a Windows service** | Installs or removes the service. See below. |
| **Update BasaltTray to …** | Shown at the top when a newer BasaltTray is out. Asks, then [updates it](#updates-of-basalttray). |
| **Update Basalt on start** | Looks for a newer Basalt each time the tray starts. |
| **Update BasaltTray on start** | Puts a newer BasaltTray in place by itself when the tray starts, before it starts Basalt. Off at first: the tray then only says that there is one. |
| **Go back to …** | Shown after an update: returns to the version before it. |
| **About** | The author, the license, both versions, and links to the projects on GitHub. [**Check for updates**](#about) is there too. |
| **Exit** | Ends BasaltTray, and Basalt with it unless it runs as a Windows service. Basalt is asked to stop first, as with Ctrl+C in its own window, and is ended only when it has not stopped after 10 seconds. `taskkill /IM BasaltTray.exe` without `/F` does the same, and so do signing out and shutting down, with less time to wait. |

### Overlay

![The overlay as a two-line bar](pics/overlay-bar.png)

The overlay shows what the server is doing without opening anything: the state, tokens per second while it writes and while it reads a prompt, how many request slots are busy and how many requests wait, GPU memory, load, power draw and temperature, and, on the bar, how full the context is. `145k / 2 × 262k` means that the running requests hold 145k tokens together, and that each of two can hold up to 262k. The speed is coloured as on Basalt's web page.

It is either a small panel in a corner, or a bar along the top or bottom of a monitor. The bar behaves like the taskbar: it takes the whole width, and maximized windows stop at it. The two-line bar also draws the expert map: which experts the model routes to right now, and how many of those lookups were served from VRAM. While the model loads, the map's cells fill up from the left with the share that is loaded.

A model that downloads fills the same cells with green from the left. The check of the finished file fills them once more, in a lighter green. When a model runs meanwhile, its experts glow on top of the green, so both show at once.

A click on the GPU memory lists the five programs that hold the most of it, and what the rest, Windows and the driver hold. The figures are what each program has on the card right now. Task Manager can show far more than that, because it counts in another way. For a Basalt on another PC there is no such list.

A right-click on the overlay opens the tray menu, and the panel can be dragged to another place.

The **Overlay** submenu of the tray menu sets it up:

- **Show overlay** turns it on and off.
- **Position:** one of six places for the panel, **Where I dragged it**, **Bar along the top** or **Bar along the bottom**.
- **Two-line bar with expert map:** the bar with one line or two.
- **Monitor:** any monitor, whatever its size and scaling.
- **Opacity**, and **Lock (clicks go through)** for a panel that should not get in the way of the mouse.

### Honey

**Honey** in the tray menu shows all that the two-line bar shows as a round honeycomb, with the bar or without it. Its cells are the experts, and the light in the middle has the colour of the state. The figures stand on two circles around it. A model that loads or a file that comes fills the cells from the rim to the middle, so that the last ones to come lie around the light.

<img src="pics/honey.png" width="320" alt="Honey, the floating honeycomb">

At its sides stand four signs, as icons. At the left a microphone for **Voice in**, and under it books for the **memory**. At the right a loudspeaker for **Voice out**, and under it a globe for the **web search**. Each is grey while it is not set up or switched off, and green when it is ready. The microphone is red while it listens, the loudspeaker orange while it speaks and crossed out while reading aloud is off. Their tooltips say what does each. A click on one of the two for the voice opens the Voice page, one on the others the page for the memory and the web search.

It can be dragged by its rim, where the figures stand, to any place on any monitor, and stays there. The cells and the light do not move it: a click on them listens, see [Voice input](#voice-input). A click on the GPU's figures lists the programs that hold its memory, and a right-click opens the tray menu. It moves only while experts are at work or something loads.

### Models

![The models window during a download](pics/models.png)

**Models…** in the tray menu opens the list of model files.

- The models are the ones Basalt lists itself, in the `docs\models\models.json` of the installed release. Sizes come from Hugging Face when the window opens. Files that are in the models folder and on no list are shown too.
- **Download** asks first, with the size, and refuses when the drive has no room. A download runs in the tray, so the window can be closed. **Stop** keeps what came, and **Continue download** goes on from there. The finished file is checked against the SHA-256 that Hugging Face publishes.
- **Use this model** makes the selected file the one Basalt runs, and restarts Basalt after asking. Another file of the same model keeps the server's options. Another model gets the KV cache, context and images option that Basalt recommends for it.
- **Delete** removes a file that is not in use.
- A file that was downloaded here is marked when Hugging Face publishes a newer one.
- Any other repository can be named as `owner/name`. Its `.basalt` files join the list.
- On the right: what Basalt says about the model, and links to its page on Hugging Face and to its guide in Basalt's own docs.

### Servers

![The servers window](pics/servers.png)

**Servers…** in the tray menu opens a window with three pages: **Basalt**, and **Memory** and **Web search** for the servers that [Quick ask](#quick-ask) uses. Each has a light at its name. The one for Basalt has the colour of the followed server's state. The other two are green when the server can be used, amber when something is in the way, red when it does not answer, and grey when none is set up. The first page is the list of Basalt servers: this PC's own, and those on other PCs that you add. The tray and the overlay follow one of them at a time. Its card says *Followed*, and the first line of the tray menu names it.

- **Add server…** takes an address such as `192.168.1.20`, `pc-name:11434` or `https://basalt.example.com`, a name, and the API key. Without a port it is 11434, and 443 for an `https` address. **Test** says whether Basalt answers there and whether it takes the key. On the other PC, sharing must be on in its settings, and its tray menu copies its key.
- **Edit…** changes a server's name, address or key. The key in the box goes with the address in the box, so clear it when the new address is another PC's. **Remove** takes it off the list, after asking. When it was the one followed, the tray goes back to this PC's Basalt.
- **Find on my network** looks for Basalt around this PC. For each of this PC's addresses that starts with `10.`, `172.16.` to `172.31.` or `192.168.`, it asks the 253 other addresses with the same first three numbers. That goes by the address alone and not by what Windows calls a private network, so the network of a VPN is asked too. It asks on port 11434, and on the port of this PC's own Basalt when that is another one. What answers is shown as *Found*, at most 24 of them, and is put on the list only when you press **Add this one…** on its card. No key is sent for this.
- While the window is open, every server is asked every second and a half, and one that does not answer every six seconds, or less often when many are silent: those wait for each other, and not the ones that answer for them. A card shows the state, the time an answer takes, the model, and the speed with its course. The right side has the selected server's speed, GPU memory, load, power draw, temperature and requests, and its expert map, which fills up while a model loads. The figures need the server's key. One that was only found shows them when it asks for no key.
- **Follow this server**, or a double-click, turns the tray and the overlay to it. Following another PC stops the Basalt that the tray started here, after asking. Basalt as a Windows service goes on. Following **This PC** starts it again. On a PC without Basalt the first server that you add is followed at once.
- While another PC is followed, **Open web page**, **Free GPU now** and **Pause** in the menu work on that PC, and **Copy API key** copies its key. The entries for this PC's own Basalt (start and stop, the log, the service, its updates) are left out, and Basalt does not have to be installed here. **Models…** and **Settings…** stay and are about this PC's own Basalt: a model that is chosen there is used when it starts the next time.
- The status says what is wrong with the followed server: *No answer*, *Starting* while its Basalt starts, *It refuses this address* when Basalt there does not accept the name it was asked under, *Not a Basalt server*, or that the key is missing or not accepted.
- **Memory** shows how long Hindsight takes to answer, how many memories it holds, when it saved something last, and its banks, with the bots that write to them.
- **Web search** shows how long SearXNG takes to answer and which search engines it asks. **Try a search** searches once for the word *weather* and shows which of them answered. Nothing else on that page searches.
- Both are asked every four and a half seconds while the window is open. The page says what is wrong, such as a key that is not accepted.
- A key is kept in `settings.json` in a form that only your Windows account on this PC can read back. It is sent only to a server that has answered as Basalt. Over plain `http` it travels unprotected, which is fine on your own network. Across the internet use `https` or a VPN.

### Quick ask

![Quick ask](pics/quick-ask.png)

Select a text in any program and press **Ctrl+Alt+Q**. A small window opens with that text, and asks the Basalt that the tray follows, this PC's or another's.

- Type a question and press Enter, or use **Translate**, **Fix spelling**, **Summarize** or **Explain**. They work on the selected text, or on what you typed, and put it into the conversation above the answer: of a long one the first lines, and **Show all** opens the rest. Shift+Enter starts a new line. A further question goes on with the same conversation. Esc closes the window.
- The name beside each message says who wrote it: **User**, or the model that answered, as Basalt names it. While you scroll through a long answer its name stays in sight. What you select and copy there is the text without the names.
- Drag the window's edges to resize it. The answer gets the extra height, and the window opens in that size the next time.
- For a picture, paste it with Ctrl+V, drop its file on the window, or pick it with **Picture…**. A screenshot works too: take one with [PrintScreen](#screenshots) and pick **Explain** there, or copy it and press Ctrl+V in the window. **Extract text** then writes out the text in it, and the other buttons and your questions work on the picture as well. Up to 8 pictures go with one question. A picture in the conversation can be clicked: it is copied, saved into the folder of the screenshots, or put by the question again, where **Extract text** and the other buttons work on it. The model must be able to read pictures, and Basalt's `--vision` must not be off.
- **Copy** copies the newest answer. **Replace** puts it where the text was selected.
- The `` ` `` marks that a model writes around names and code are not shown, and what stands between them has the terminal's font. One that can belong to a command stays. **Copy** and **Replace** give the answer as the model wrote it, with its marks. All of them are shown in the answers to **Translate**, **Fix spelling** and **Extract text**, in those of a bot that does its one job at once, and in the rest of a conversation once you ask for Markdown in it.
- When the model is not loaded, the first answer waits until it is, and the window says how far it is.
- The text is fetched by copying it. The clipboard then gets back what it had: text, files or a picture. When it holds only something else, nothing is copied, so paste the text into the window instead.

**Bots…** opens the list of bots. Four are there at first: *Assistant*, *Translator*, which only translates, *Terminal*, which only helps with commands for a terminal, and *Voice*, the one that you speak to, see [The Voice chat](#the-voice-chat). These four can be changed but not removed. Add as many as you like. Each has:

- a **name** and a **shortcut** of its own. Click the box and press the keys;
- **instructions**: what it is and does, in your words;
- **Does its one job at once**: it works on the selected text as soon as it opens, without a question;
- a **memory bank** and, if you like, other banks that it **also reads** and never writes to;
- whether it **remembers** its conversations. That is the same as the tick at **Hindsight Memory** in the window, which stays as you leave it, for each bot;
- whether it **may search the web**. **Search the web** in the window decides it for one conversation.

*Terminal* has memory and web search like the others, but no job that it does at once. In the place of that tick it has a **Shell**: Windows PowerShell or Command Prompt.

Memory needs a [Hindsight](https://github.com/vectorize-io/hindsight) server: give its address and, if it has one, its key under **Servers…**, on the page **Memory**, and press **Connect**. Without a port it is 8888. Quick ask works without it too, and then remembers nothing.

- Before an answer, the bot's banks are searched for what has to do with the question. **2 memories used** under the answer shows what was found. A typed question waits at most 8 seconds for that, a job on a text 2 seconds.
- A click on **2 memories used** opens the bot's memories, with the ones that went with the answer first. Tick what the bot should forget and press **Delete**. What Hindsight concluded from a fact goes with it. Hindsight keeps deleted facts in its archive, and **Undo** brings the last ones back while the window is open. Memories from banks that the bot only reads cannot be deleted here.
- When the window closes, or you pick another bot in it, the conversation goes to the bot's bank if **Hindsight Memory** is ticked. That includes what the buttons did, such as a translation. Of a picture only the text of the conversation is kept. Hindsight takes the facts out of it with its own language model.
- A bank that is not there yet is made with the first conversation. Each bot starts with a bank of its own, named after it like `BasaltTray::Translator`, so none knows what another was told. Giving a bot another bank name points it to another bank: what the old one holds stays there.
- Of the banks that a bot also reads, only the *observations* are searched, which are what Hindsight sums up from single facts. Searching a large bank whole can take many seconds on a server without a GPU.
- Conversations and selected texts go to the Hindsight server only when they are remembered. The question, with the start of the selected text, goes there for every search. The *Terminal* bot adds some of the output that you gave, the command and the end of it, or all of it up to 500 characters, only while **Hindsight Memory** is ticked. Over plain `http` that travels unprotected.

Web search needs a [SearXNG](https://github.com/searxng/searxng) server of your own: give its address on the same page and press **Test**, which searches for nothing. Without a port it is 8888. SearXNG gives its results to programs only when its `settings.yml` allows JSON, which it does not at first:

```yaml
search:
  formats:
    - html
    - json
```

- The model decides whether a question needs a search, and with which words. It can search up to four times in a row before it answers. The window says what it searches for, and **8 pages found** under the answer lists the pages, to open in your browser.
- It reads the titles and extracts that the search engines show, not the pages themselves.
- The search words go through your SearXNG to public search engines. The model is told to put nothing private in them, but nothing enforces that. For a private text or question, untick **Search the web**.
- The buttons for a text, such as **Translate**, never search.

### Terminal bot

![Quick ask with the Terminal bot](pics/terminal-bot.png)

Pick *Terminal* in Quick ask, or give it a shortcut under **Bots…**. Beside the conversation the window then has a terminal with a real shell: Windows PowerShell or Command Prompt, as **Shell** under **Bots…** says. It is your shell, with your rights and your PowerShell profile, and it starts where the last one was, or in your user folder. Type in it as in any terminal. The bot never types there and never runs anything. It writes commands, and what happens to them is up to you:

1. Ask what you want to do. With the question the bot is told which shell it is and which folder the terminal is in. Of what the terminal shows it is told nothing.
2. The commands of the answer stand on cards, up to 20 of them, when the model sets them apart as blocks, as it is told to. **Put in terminal** types a command at the prompt and does not run it: read it there, change it if you like, and press Enter yourself. Ctrl+Enter beside the question does the same with the first command of the newest answer. **Copy** copies the commands of the card.
3. To ask about what came of it, press **Ask about the output**, or Ctrl+Shift+Enter. That asks your question together with what the line beside the button names: the last command with all that it showed, also while it still runs, or what you selected in the terminal. While no command is known, as before the first one or after Ctrl+L in PowerShell, it is the last lines since the screen was cleared, up to 60. Without a question it asks what went wrong, or what the output means.

- **What the bot sees of the terminal** is what that button gave, and nothing else. It stands in the conversation above the answer, so nothing that was given is hidden, and goes along with your next questions too: the last four that you gave do. Nothing is taken out of it either: a password that stands in the output goes along. Of a long output the first 1,500 and the last 4,500 characters go. When the tray follows the Basalt of another PC, a line under the terminal names it.
- **Put in terminal** is there only while the shell waits at an empty prompt. While a program runs, or with something typed at the prompt, a card has **Copy** alone. After a command was put, Enter counts only when it was let go half a second before, so the Enter of Ctrl+Enter cannot run what you have not read yet.
- A line above a command warns of what is well known to do harm, such as a delete of a whole folder or with a `*`, `format` or `shutdown`. The list is short: many commands that can delete, overwrite or change something have no such line, so read what you run. Characters that cannot be seen are removed from a command, and the card says so. A block of more than 20 lines or 2,000 characters is only to copy, and so is one command over several lines, such as a loop: paste that with Ctrl+V.
- **Memory and web search** work as for the other bots. What is remembered is the conversation that the window shows: the questions, the answers and the output that you gave. The shell, its folder and the commands that you put in the terminal are told with it. The words of a web search can come from the output that you gave: the model is told to search for the general words of an error and for no name, path or key in it, but nothing enforces that. When it matters, untick **Search the web**.
- Ctrl+V pastes into the terminal. Several lines are asked about first, since each runs as it arrives. Only a last one without a line end waits for your Enter. Tabs in it become spaces, and characters that cannot be seen are taken out. Ctrl+C copies what is selected there, and stops a command when nothing is selected. F6 goes from the question to the terminal and back. Esc in the terminal is the shell's key.
- **The window stays** while you work in others: they may lie over it, it can be minimized, and it has a button in the taskbar. You can ask another bot meanwhile, in a window of its own. The shortcut of *Terminal*, or a pick of it there, brings the window back; the shortcut also takes along what is selected in the program in front, into your question. In front, the shortcut closes it.
- **Closing ends the shell** and what runs in it: when the window closes, when you pick another bot in it, and with **New shell**. A program with a window of its own that you started there, such as an editor or a browser, stays open. What `start /b` and `Start-Job` started has none, and ends too. While a command still runs, Esc, a shortcut and the pick of another bot only say so the first time, and count when you repeat them within five seconds, not at once: a key that is still held does not count. The window's X closes at once.
- Drag the left or the right edge for a wider terminal, the lower or the upper one for a higher one. That size is kept apart from the one that the window has with the other bots. The terminal keeps the last 5,000 lines, to scroll back to with the wheel or Shift+Page Up.
- When BasaltTray itself runs as administrator, the terminal stays off: every command put there would have those rights.

It is a small terminal for commands and what they show, and some things are not promised. `ssh` was not tried. It starts Windows PowerShell 5.1, not PowerShell 7. Lines do not wrap anew when the width changes, programs do not get the mouse, links cannot be clicked, and not every wide character has its exact width. After a program gave its console another size, as `mode con cols=100` does, lines can end in the wrong place until the window gets another size. Command Prompt does not say whether a command failed, so the bot is not told. On a Windows whose console does not pass on the marks that BasaltTray puts around the prompt, the cards have **Copy** alone, and the button gives the last 60 lines. After you gave the shell another prompt, as with `prompt $G`, the cards have **Copy** alone too, and all that follows counts as the output of that command, until **New shell**.

### Voice input

Hold a shortcut, speak, and let go. What you said is written down and asked as a bot's question. For as long as the microphone is open, a note by the mouse says **Honey is listening**, or the name that you gave it, and so do the overlay and [Honey](#honey). The note goes where the mouse goes. On the honeycomb it stands under that.

<img src="pics/voice-note.png" width="558" alt="The note by the mouse: Honey is listening, and a sentence that is read aloud with the word that is said now in red">

*Above while it listens, below while the answer of [the Voice chat](#the-voice-chat) is read aloud, with the word that is said now in red.*

Three things listen:

- **A shortcut of its own**, set on the Voice page: held down in any program, it listens until you let go. What you said goes to the bot that the page names.
- **A bot's own shortcut**, held for a moment in place of pressed: what you said goes to that bot. Pressed, it opens the bot as before. The page can switch this off.
- **Honey's honeycomb**, anywhere on its cells: a click, and it listens until the next click. Or held down, it listens until you let go.

What happens with the words:

- A selected text goes with the question as it does with a typed one: select a paragraph, hold the shortcut and say what to do with it. To a bot that does its one job at once, such as the translator, what you said is the text.
- While that bot's window is open, what you say goes into the same conversation. Behind something that is typed in its box already, or while an answer is being written, it waits in the box for you to send.
- Held and nothing said, a bot's shortcut does what a press does. After the honeycomb or the shortcut of its own, a note says for a moment that nothing was heard.
- The microphone is open only while the shortcut is held, and for a minute and a half at most. The recording is kept nowhere: it goes to the speech program and is gone.

**Servers…** has the page **Voice** for all of it. Under **Listening**:

- **On this PC.** Basalt cannot take speech, so something else writes it down. **Install…** downloads, after asking, [whisper.cpp](https://github.com/ggml-org/whisper.cpp)'s program for Windows from its GitHub releases and the model `ggml-large-v3-turbo-q5_0` from Hugging Face, about 560 MB together, each checked against its published SHA-256. Nothing is installed in Windows: both lie in the folder `voice`, and deleting that folder removes them. The program is started without a window when you talk, for this PC alone and on the processor, so that it takes no GPU memory from Basalt. It is ended when nobody has talked for ten minutes, and with the tray. On a fast processor a sentence is written down in a few seconds.
- **On another PC.** The address of a speech server that takes recordings the way OpenAI's servers do, at `/v1/audio/transcriptions`, or of whisper.cpp's own server. Empty: this PC does it.
- **Usual language** and **Second language.** The language that you mostly speak, or found out by itself. Found out by itself, the model can take a word or two for any language on earth and write them down in that one. With a second language it finds out which of the two it hears, and what it takes for a third one is written down again as the usual one.
- **Words to know.** Names and terms that it should know how to write.
- **Microphone**, with a test that records three seconds and plays them back. The one that Windows uses, or one by name. When the chosen one does not open, a wireless headset that is switched off for one, another one records and the note says which.
- Whether a short sound marks the moment the microphone opens and closes. It stands under **Sound output**, in the other column.

When Windows does not open the microphone within four seconds, the tray says so and goes on without it. What Windows said of each microphone is in `logs\microphone.log`. An error for every microphone and for the sound output at once means that the Windows Audio service itself is out of order. **Restart the Windows sound service** on the Voice page brings it back, after Windows asked for administrator rights, and so does restarting the PC.

### Spoken answers

The answer to a question that was spoken is read aloud, and with a tick on the Voice page the answer to a typed one too. It is read sentence by sentence while the answer is still being written, so that it begins after the first sentence and not after the last. Blocks of code are left out. **Esc**, a new question, the stop button or opening the microphone again ends it at once, and a first Esc ends only the voice and leaves the window open.

Under **Speaking** the Voice page has:

- **On this PC.** **Install…** downloads, after asking, the newest [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) for Windows and the voice model [Kokoro](https://huggingface.co/hexgrad/Kokoro-82M) from sherpa-onnx's GitHub releases, about 370 MB together, each checked against its published SHA-256. Nothing is installed in Windows: the program lies in `voice\sherpa` and the model in `voice\kokoro`, and deleting those folders removes them. The program runs without a window, on the processor, only while something is read aloud. When Basalt is checked for updates, a newer sherpa-onnx is fetched as well, without a question. It is tried once with the voice before it takes the place of the one that works, and one that does not speak here is left out.
- **Name.** What it is called: in the tray menu, in the note while it listens, and when the test says who it is. Empty: Honey.
- **Voice.** One of Kokoro's 28 English voices, American or British, women and men, with a test that says a sentence. Bella unless another is chosen.
- **Speed**, from 70 to 150 percent.
- Whether the answer to a spoken question is read aloud, and whether those to typed questions are too.
- **Sound output**, with a test that plays a sound there.

The voices speak English: an answer in another script, such as Greek, is not read aloud, and one in another language that is written in Latin letters is read as if it were English. The program says only words that stand in its word list, so the tray writes figures, units and signs out as words first, `2.5 GB` as *two point five gigabytes*, and gives it the sound of each word that the list lacks: a known word with its ending, an abbreviation by its letters, and a name in pieces that the list has. Such a name can sound odd. What the program said of a text that it could not say is in `logs\speak.log`.

### The Voice chat

What you say to the honeycomb, or with the shortcut that only listens, goes to the **Voice** bot, unless the Voice page names another bot under **It asks**. This bot has one conversation, and that stays for as long as BasaltTray runs: it knows what was said before, so that "keep going" means something. No window opens for it.

- The note by the mouse shows what you said and what becomes of it, such as that the model loads. Then it shows the sentence that the voice says, with the word that it is at in red. The voice does not tell when it says which word: that is worked out from the text and from the pauses in the sound. It is near, mostly within a word, and not exact.
- What cannot be heard is shown. The window comes, without taking the keyboard, when the voice is not set up or reading aloud is switched off, when no sound comes out, when the answer is in another script or only code, when another window's question cut the voice off, and when there was no answer. Opening the microphone cuts the voice off too, and that brings no window: it is your doing.
- **Voice chat…** in the tray menu opens the conversation, and so does the bot's own shortcut, if you give it one, and picking **Voice** in a Quick ask window, which takes along what is typed there. Closing that window only puts it away. You can type there too: the answer to a typed question brings no window back.
- **Clear** in that window starts the conversation anew. With the tick at **Hindsight Memory**, what was said goes to the bot's memory first. It also goes there when BasaltTray exits.
- Speaking in the middle of an answer ends that answer and asks the new question.
- However long the conversation gets, the model is given its newest twenty questions with their answers.
- Saving changes in **Bots…** ends the conversation.

The Voice bot is told to answer as one speaks: briefly, without lists, tables or code unless you ask for them. Like every bot's, its instructions can be changed in **Bots…**.

### Screenshots

Press **PrintScreen** in any program, or pick **Screenshot** in the tray menu. The screen stands still as it was at that moment, a little darker, on every monitor. Drag over the part that you want: it shows as it was, with its size in pixels at its corner.

![The screenshot tool: a part of the screen with a box, an arrow and a blur drawn on it, and the bars with Copy, Save and Explain](pics/screenshot.png)

- The part can be moved by dragging in it, and sized by dragging its edges or corners. The arrow keys move it by a pixel, and by ten with Shift. Dragging beside it picks a new part. It can lie across two monitors, also ones with different scaling.
- The bar at its side draws on it: **pen**, **line**, **arrow**, **rectangle**, **marker**, **text** and **blur**, in one of eight colours. **Undo**, or Ctrl+Z, takes back what was drawn last. A tool that is clicked a second time is put down, and the part can be moved again. Blur turns what is under it into squares of one colour each, for a name or a key that is not to be read.
- The bar under it says what becomes of the part:
  - **Copy**, or Ctrl+C, puts it on the clipboard.
  - **Save**, or Ctrl+S, writes it as a PNG file into `Pictures\Screenshots`, or into the folder that you set, named after the day and the time. A note says so, and a click on the note shows the file in its folder.
  - **Explain**, or Ctrl+E, opens [Quick ask](#quick-ask) with the screenshot and asks the bot at once what it shows. You can go on asking in that window. The model must be able to read pictures.
- **Esc** closes it with nothing done. So does another program that comes to the front.

The picture has one pixel for each pixel of the monitor, and shows what the screen showed, BasaltTray's own bar and honeycomb included. The mouse pointer is not in it. Bright HDR content can look pale in it, and protected video is black. Nothing leaves the PC, except that Explain sends the picture to the Basalt that the tray follows.

**Servers…**, **Screenshots** sets the shortcut, the folder, the bot that explains and what it is asked.

Only one program can have the PrintScreen key:

- When another screenshot program has it, BasaltTray says so, and the page shows it. Exit that program, or pick another shortcut there, such as Ctrl+PrintScreen.
- Windows 11 opens its own Snipping Tool with PrintScreen, unless "Use the Print screen key to open screen capture" is off in its settings under Accessibility, Keyboard. The page says when that is on, and has a button that opens those settings. BasaltTray changes nothing there itself.

### Settings

![The settings window](pics/settings.png)

**Settings…** in the tray menu. The window also opens by itself in a folder that was never set up.

- **Model:** picked from Basalt's list. A model that comes in several files has a line for each. For any other repository on Hugging Face, use the models window. The folder can be any folder, such as the models folder of another Basalt.
- **Server:** the name that programs ask for, the port (11434 is Ollama's, so programs made for Ollama find Basalt there), the longest context, requests at once, KV cache, images, after how many idle seconds the GPU is freed, and whether the model is loaded at the first request or at start. **Other options** takes what else `basalt serve` accepts, except the address and the key: those follow the Network setting.
- **Network:** lets other devices on the network connect, with an API key: your own, or a new one when the box is left empty. The tray offers to add the Windows Firewall rule.
- **Program:** language and theme.

Changes are saved with OK. If Basalt runs, the tray asks before it restarts it.

### About

![The About window](pics/about.png)

**About** in the tray menu shows who made BasaltTray, its version and the installed Basalt's, and links to the projects. **Check for updates** there looks for a newer BasaltTray, a newer Basalt and a newer model file, and the window says what it found. While another PC is followed, it looks for a newer BasaltTray alone.

### Updates of BasaltTray

Soon after its start and then once a day the tray asks GitHub for the [releases of BasaltTray](https://github.com/sirnicolas21/Basalt-Tray/releases). When there is a newer one, a notification says so once, and the tray menu and the About window offer it. Pre-releases count too. Nothing but the question for the list is sent.

- **Update now** downloads the new `BasaltTray.exe` and checks it against the SHA-256 that GitHub publishes, and that it is the version that its release says. Then the tray closes as with Exit, the new file takes the place of the old one, and the new tray starts. That takes a few seconds. Basalt restarts with it, unless it runs as a Windows service.
- **On start:** with **Update BasaltTray on start** ticked, this happens without a question when the tray starts, and Basalt starts after it. While the tray runs, it only tells you.
- **A command in the terminal** of Quick ask would end with the old BasaltTray. The question before the update says so when one is running. When you started one while the new version was being downloaded, the update waits for your click on the notification.
- **When the new version does not start,** the old file goes back and starts again. The tray says so, and does not try that release again by itself. `logs\update.log` has the reason.
- **In Program Files** Windows asks for permission, also with the tick. The Basalt service is not interrupted: it uses the new file from its next start. Until the PC restarts, the old file can stay there as `BasaltTray.removed.exe`.

There is no second program for this: Windows lets a program that runs be renamed, so BasaltTray makes room for its own successor. To turn the look at GitHub off, set `trayUpdates` in [settings.json](#settingsjson) to `"off"`. **Check for updates** in the About window still works then.

### Language and theme

![The models window in Greek](pics/models-greek.png)

English and Greek, light and dark. Both follow Windows unless one is chosen in the settings window, and a change shows without a restart. A Models, Servers or Quick ask window that is open shows all of it when it is opened again.

### Basalt as a Windows service

**Run Basalt as a Windows service** in the tray menu installs the service `BasaltServer`, after asking. Windows asks for administrator permission once. The same menu entry removes it again.

A service has every right on the PC, so what it runs must not be a file that any program can change. That is why it is installed only when BasaltTray is in Program Files. Anywhere else the menu entry says so, and offers two ways:

- **Move it now:** BasaltTray closes completely, as with Exit, and Basalt with it. After Windows' question it copies `BasaltTray.exe` and the settings to `C:\Program Files\BasaltTray`, downloads the same version of Basalt there, with a Python of its own, installs the service and starts again from there. Then it removes from the old folder what it moved, and the old copy of Basalt. The models, the logs and your own files stay. When something goes wrong or you say no, the old tray starts again and nothing is missing.
- **I'll move it myself:** the steps, with the names of the files.

To leave Program Files again, use [**Move installation…**](#moving-to-another-folder) in the settings window. It removes the service too.

In Program Files some things are different:

- The tray keeps its settings and logs in `%LOCALAPPDATA%\BasaltTray`, as it cannot write beside itself there. The models are in the folder that is set.
- The service has a copy of what it needs of the settings: the model, the options and the key. When you change one of these, Windows asks for permission before the service gets it.
- Updating Basalt asks you first. For that, and for going back, Windows asks for permission.
- The service does not take the options `--config`, `--vision-exe` and `--engine-bin`, which can name a program anywhere on the PC.
- The service looks for CUDA and FFmpeg only in folders of the PC's search path (the system one, not your own) that are under Program Files and that only administrators can change. The CUDA toolkit's own installer puts it in such a place.

About the service itself:

- Basalt then starts with the PC, before anyone signs in, and keeps running when BasaltTray exits.
- The tray's Start, Stop and Restart act on the service, and so do updates and changed settings. The account that installed the service may start and stop it without being asked for permission again.
- The service is `BasaltTray.exe --service`: the same file, without a tray icon or a window. It reads the `settings.json` and `basalt-args.txt` beside it when it starts and does not change them. When `settings.json` cannot be read it does not start Basalt.
- When Basalt ends by itself, Windows starts the service again after a minute.
- What installing and removing did, and why a start failed, is in `logs\service.log` in the Basalt folder.
- Installing it gives the whole Basalt folder the rights that Program Files has, also files that were moved there and had others. It is refused when a link in that folder leads out of it.
- It runs under the Local System account. Keep that in mind before you also turn on network sharing.
- The service does not see network drives that are mapped to a letter for your account. Keep the models folder on a disk of the PC.
- A service that an older BasaltTray installed from another folder goes on. The tray shows the message about Program Files when it starts.

### Moving to another folder

**Move installation…** in the settings window takes BasaltTray, its settings and Basalt to a folder that you pick. From Program Files it suggests the folder that your `models` folder is in.

- BasaltTray closes completely, as with Exit. It copies Basalt to the new folder and checks it there, copies `BasaltTray.exe` and the settings, starts from there and clears the old folder. Only Basalt's Python part is made anew, which can need the internet.
- The models stay where they are, and are used from there. The logs and your own files in the old folder stay too, and going back to the previous version of Basalt is not possible after the move.
- From Program Files it also removes the Windows service, the folder there and the settings and logs in `%LOCALAPPDATA%\BasaltTray`. Windows asks for permission. `BasaltTray.removed.exe` can stay there until the PC restarts: Windows deletes it then.
- When something goes wrong or you say no, the old tray starts again and nothing is missing.
- To move into Program Files, turn on **Run Basalt as a Windows service** in the tray menu.

### First start in a new folder

1. Download `BasaltTray.exe` from the [releases page](https://github.com/sirnicolas21/Basalt-Tray/releases), put it into an empty folder and start it. It needs the [.NET 11 Desktop Runtime](#requirements).
2. It asks what it is for on this PC. **Follow another PC** needs nothing here: give the address and key of the PC where Basalt runs, or look for it with **Find on my network**, and the tray follows it. **Run Basalt here** goes on with the next step. **Not now** leaves it for the next start.
3. The settings window opens. Pick the model and set the values, or press **Copy from another folder…** to take them from a folder where Basalt already runs. The model of that folder is then used where it is, not downloaded again, and its list of servers comes along when this folder has none. Before Basalt is installed, the list of models is the newest release's, from GitHub. For a model that is not in it, press OK, say no to the download, and name its repository in the models window.
4. After OK it asks before it downloads Basalt, and before it downloads the model.

## Requirements

- Windows 11, 64-bit.
- To run: the [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0) (x64), or a later one. Without it Windows shows a message with the download link when the program starts.
- To build: Visual Studio 2026 with the *.NET desktop development* workload, or the .NET 11 SDK alone.

## Build

Open `BasaltTray.slnx` in Visual Studio 2026.

| Configuration | What a build does |
| --- | --- |
| **Debug** | Builds into `bin\`. Started from there (F5), it takes the folder it is in for the Basalt folder, or works on the one that you name (see below). |
| **Release** | Builds and makes the single file, `bin\Release\net11.0-windows\win-x64\publish\BasaltTray.exe`. It is also copied into the Basalt folder that you name. |

Without Visual Studio, `build.bat` does the Release build. It is this command:

```powershell
dotnet build BasaltTray.csproj -c Release
```

Only one BasaltTray runs at a time, and a running one keeps its file open. So exit it from its tray menu before a Release build, and before starting a Debug build. The Basalt service runs the same file: stop it too before a Release build.

A clone can be anywhere, and a build writes only inside it and into NuGet's own package cache. To have each Release build put `BasaltTray.exe` into your Basalt folder, and Debug work on that folder, make a file `BasaltTray.csproj.user` beside the project. Git leaves it out:

```xml
<Project>
  <PropertyGroup>
    <BasaltFolder>D:\basalt</BasaltFolder>
  </PropertyGroup>
</Project>
```

The About window links to the repository that `RepositoryUrl` in `BasaltTray.csproj` names, and the tray looks for newer versions of itself there. A fork can put its own there; when it is empty, both are left out.

### Releases

The tray of everyone who has BasaltTray finds a release on GitHub by itself when these three fit together:

- The tag is `v` and the `Version` in `BasaltTray.csproj`, such as `v0.0.0.5`. An exe that has another version than its tag is not installed.
- The file is named `BasaltTray.exe`, and it is the one in `publish`. The much smaller one in the folder above it does not start alone.
- The release is published. A draft is not seen, a pre-release is.

### Tests

`tests` holds programs that build the tray's own sources and try them, one folder for each part. They need Python 3 as well:

```powershell
python tests/run.py
```

That runs all of them, in about a quarter of an hour. `python tests/run.py Core Models` runs only those two, and `--help` lists the rest. Windows, a tray icon and an overlay bar come and go on the screen meanwhile. Stand-ins on this PC take the place of Basalt, GitHub, Hugging Face, Hindsight and SearXNG, so no Basalt and no model is downloaded, and a Basalt that runs on the PC is left alone. Only `Core` also asks the real GitHub and Hugging Face, for their lists. `Install` also uses the PC's own `uv`, when there is one. `Terminal` starts the PC's own Command Prompt and Windows PowerShell, without your profile and without keeping what is typed among your own commands. They run in a folder of the run, and some start in your user folder or in one of Windows', where they change nothing. For what must never reach a shell it starts `ttyprobe` in a shell's place, a stand-in that writes down every byte that it is given.

`tests/texts.py` checks that every text of the program has its Greek one.

## Files in the Basalt folder

In Program Files, `settings.json`, `basalt-args.txt`, `api-key.txt` and the tray's own logs are in `%LOCALAPPDATA%\BasaltTray`. The first three have a copy for the service beside the program, and the logs of the service, the move and Basalt's updates are in `logs\` there.

| File or folder | What it is |
| --- | --- |
| `settings.json` | The tray's own settings. Edits are picked up while it runs: language, theme, overlay, `updateOnStart` and the servers at once, the model and sharing when Basalt starts next. |
| `basalt-args.txt` | The options that `basalt serve` is started with, on one line. |
| `api-key.txt` | The key that other devices need. Written when sharing is turned on: the one from the settings window, or a new one. |
| `versions\<tag>\` | Each installed Basalt release. |
| `current` | A link to the release in use. |
| `models\` | The model files, unless another folder is set. Beside a file: a `.sha256` note of its download, and a `.part` file while a download is not complete. |
| `uv\` | A copy of uv, only when the PC had none, and always in Program Files. |
| `python\` | Basalt's Python, only in Program Files. Elsewhere it is where uv keeps its Pythons. |
| `logs\basalt.log` | The server's output since its last start. |
| `logs\update.log` | What the last install, update or download did. |
| `logs\overlay.log` | What the overlay got when it asked the server: one line each time that changes. Started anew when it is over 1 MB. |
| `logs\tray-errors.log` | Errors in the tray's own windows, when there were any. The tray keeps running after one, so that Basalt does too. |
| `voice\` | This PC's speech program, in `whisper\`, and its model. Only after voice input was set up here. In Program Files it is in `%LOCALAPPDATA%\BasaltTray`. |
| `voice\sherpa\`, `voice\kokoro\` | The program that speaks and its voice model. Only after the voice was set up here. |
| `logs\voice.log` | The speech program's output since its last start. |
| `logs\microphone.log` | What Windows said of each microphone the last time one was opened. |
| `logs\speak.log` | What the program that speaks said of a text that it could not say, and of its updates. |
| `logs\service.log` | Installing, removing and failed starts of the Windows service. |
| `previous-version.txt`, `skipped-version.txt` | The version to go back to after an update, and the version that is skipped after going back. |
| `settings.broken.json` | A `settings.json` that had a mistake in it, kept when the tray saved its own again. It is the file as you wrote it, so a key that you typed into it is readable there: delete the file once you have what you need from it. |

### settings.json

```json
{
  "updateOnStart": true,
  "trayUpdates": "tell",
  "skippedTray": "",
  "language": "system",
  "theme": "system",
  "model": {
    "repo": "jesdga/Qwen4-35B-A3B-Basalt",
    "file": "Qwen4-35B-A3B-NVFP4.basalt",
    "folder": ""
  },
  "network": {
    "share": false
  },
  "servers": {
    "use": "",
    "list": []
  },
  "ask": {
    "width": 680,
    "answerHeight": 300,
    "terminal": {
      "width": 660,
      "answerHeight": 300,
      "shell": "powershell"
    },
    "memory": {
      "address": "",
      "key": ""
    },
    "search": {
      "address": ""
    },
    "bots": [
      {
        "kind": "assistant",
        "name": "Assistant",
        "hotkey": "Ctrl+Alt+Q",
        "instructions": "",
        "atOnce": false,
        "bank": "BasaltTray::Assistant",
        "also": [],
        "remember": true,
        "web": true
      }
    ]
  },
  "overlay": {
    "show": true,
    "position": "bar-bottom",
    "lines": 2,
    "monitor": "",
    "opacity": 85,
    "locked": false,
    "dragX": 10000,
    "dragY": 0
  },
  "voice": {
    "server": "",
    "language": "auto",
    "second": "",
    "words": "",
    "hotkey": "",
    "bot": "",
    "botHotkeys": true,
    "microphone": "",
    "output": "",
    "sounds": true,
    "name": "",
    "voice": "af_bella",
    "speed": 100,
    "readAloud": true,
    "readTyped": false
  },
  "screenshot": {
    "hotkey": "PrintScreen",
    "folder": "",
    "bot": "",
    "ask": "",
    "colour": "#E84855"
  },
  "honeycomb": {
    "show": false,
    "monitor": "",
    "x": 9800,
    "y": 9500
  }
}
```

- `updateOnStart`: look for a newer Basalt each time the tray starts.
- `trayUpdates`: what to do about a newer BasaltTray. `"tell"` says that there is one, `"start"` also puts it in place when the tray starts, `"off"` does not look.
- `skippedTray`: the release of BasaltTray that did not start on this PC. It is not tried again by itself.
- `language`: `system` for the language Windows shows, `en` or `el`.
- `theme`: `system` for Windows' own light or dark setting, `light` or `dark`.
- `model.repo`, `model.file`: the model's repository on Hugging Face, as `owner/name`, and its file.
- `model.folder`: empty means `models\` beside this file. Otherwise a folder with its whole path.
- `network.share`: `true` starts the server for the whole network (`--host 0.0.0.0`) with the key in `api-key.txt`. `false` keeps it to this PC. The settings window makes the key; without `api-key.txt` the server stays on this PC.
- `servers.list`: the Basalt servers on other PCs, each with a `name`, an `address` as `http://host:port`, and a `key`. The servers window writes the key, protected by Windows for your account. A key typed into the file by hand is taken, and the tray writes it back protected the next time it reads the file. A key that was protected for another Windows account or PC cannot be read here: it is left in the file as it is, and the server has no key until you give one with **Edit…**.
- `servers.use`: the address of the one that the tray follows, as it is on the list. Empty means this PC's own Basalt. An address that is not on the list is not followed, and the tray says so. Naming another PC here by hand stops the Basalt that the tray started on this PC without the question that the servers window asks.
- `ask.width`, `ask.answerHeight`: the size that Quick ask's window was dragged to with any bot but *Terminal*, at 100% scale. The rest of its height follows from what is in it.
- `ask.terminal`: for the *Terminal* bot. `width` is the width of its terminal, 420 to 3000, and `answerHeight` the height of the answer beside it, 260 to 5000, both at 100% scale. `shell` is `powershell` for Windows PowerShell or `cmd` for Command Prompt. It is one of these two names, never a path: anything else is `powershell`.
- `ask.memory`: the Hindsight server's `address` as `http://host:port`, and its `key`. An empty address means no memory. The key is kept like a server's.
- `ask.search`: the SearXNG server's `address`, as `http://host:port`. Empty means no web search.
- `ask.bots`: the bots of Quick ask. `hotkey` is empty or like `Ctrl+Alt+Q`, `also` lists the banks that are only read, and an empty `bank` means no memory. An empty list gives the first four again. `kind` is `assistant`, `translator`, `terminal` or `voice` for the four that BasaltTray comes with, which cannot be removed in the window, and empty for your own. `web` lets the bot search the web; without it that is `true`, except for a bot with `atOnce`. The `terminal` bot has its `bank`, `also`, `remember` and `web` like any bot, but no job that it does at once: whatever the file says, its `atOnce` is `false`. A list without it gets it back as the last bot, with a bank of its own, `remember` and `web`, unless the list has 50 bots already. A bot named `Terminal` with an empty `kind` is taken for it as it is, since a BasaltTray from before this bot writes the kind back empty. The same holds for the `voice` bot, whose name is `Voice` at first.
- `overlay.show`: the overlay is shown.
- `overlay.position`: `top-left`, `top-middle`, `top-right`, `bottom-left`, `bottom-middle`, `bottom-right`, `dragged`, `bar-top` or `bar-bottom`.
- `overlay.lines`: `1` or `2`, for the bar. The expert map needs two.
- `overlay.monitor`: empty means the main monitor.
- `overlay.opacity`: 25 to 100.
- `overlay.locked`: mouse clicks go through the panel.
- `overlay.dragX`, `overlay.dragY`: where the panel was dragged to, in 1/10000 of the free width and height.
- `voice`: what the Voice page of the servers window sets. `server`: the address of another PC's speech server, empty for this PC's own. `language`: the usual one, `auto` or a code such as `el`. `second`: another language that is spoken too, empty for none. `words`: names and terms to know. `hotkey`: the shortcut that only listens. `bot`: the name of the bot that it asks, empty for the first. `botHotkeys`: a bot's own shortcut listens while it is held. `microphone`, `output`: by name, empty for the ones that Windows uses. `sounds`: a short sound when the microphone opens and closes. `name`: what the voice is called, empty for Honey. `voice`: one of Kokoro's voices, such as `af_bella` or `bm_george`. `speed`: its pace in percent, 60 to 160. `readAloud`: the answer to a spoken question is read aloud. `readTyped`: the answer to a typed one too.
- `screenshot`: what the Screenshots page of the servers window sets. `hotkey`: the shortcut that takes one, empty for none. `folder`: where Save writes, empty for `Screenshots` in your pictures. `bot`: the name of the bot that explains one, empty for the first that takes pictures. `ask`: what it is asked, empty for explaining the picture. `colour`: what was drawn with last.
- `honeycomb.show`: Honey, the floating honeycomb, is shown. `monitor`, `x` and `y` say where, as for the overlay.

A value that is missing or makes no sense has its default, and a number outside its range becomes the nearest one inside it. In a file without `network.share`, sharing is on when `api-key.txt` is there. A file with a mistake in it is not used, and is kept as `settings.broken.json` when the tray saves again.

## Source

| File | What is in it |
| --- | --- |
| `Program.cs` | Start: one instance, the Basalt folder, the service's entry points. |
| `Tray/Tray.cs` | The tray icon, its menu, and the order of the background work. |
| `Tray/Overlay.xaml` | The panel and the docked bar. |
| `Tray/Honeycomb.cs` | Honey, the floating honeycomb. |
| `Tray/Faults.cs` | Keeps the tray running after an error in one of its windows, and logs it. |
| `Tray/Signals.cs` | Ending when Windows or `taskkill` asks for it. |
| `Forms/SettingsWindow.xaml` | The settings window. |
| `Forms/ModelsWindow.xaml` | The models window. |
| `Forms/ServersWindow.xaml` | The servers window. |
| `Forms/ServerCard.cs` | One server in its list, with its figures. |
| `Forms/ServerDialog.xaml` | The dialog to add a server or change one. |
| `Forms/HelperPage.xaml` | Two more of its pages: the server for memory, and the one for web search. |
| `Forms/VoicePage.xaml` | Its page for the voice: listening and its shortcuts, the microphone, speaking with its name and voice, and the sound output. |
| `Forms/ShotPage.xaml` | Its page for screenshots: the shortcut, the folder, and the bot that explains one. |
| `Forms/HelperCard.cs` | How those two servers are, with their figures. |
| `Forms/Light.cs` | The colours of a server's state. |
| `Forms/AboutWindow.xaml` | The About window. |
| `Forms/Question.xaml` | The window for a question. |
| `Forms/WorkWindow.xaml` | The progress of a move or an update that runs with administrator rights. |
| `Ui/Shell.cs` | What the windows share: the application object, the theme, the icon. |
| `Ui/Pane.cs` | The base of every window: where it opens, and how it closes. |
| `Ui/Theme.xaml` | The styles, on top of WPF's Fluent theme. |
| `Ui/TrayMenu.cs`, `Ui/Entry.cs` | The menu of the tray icon, and one line of it. |
| `Ui/T.cs` | `{l:T '…'}`, a translated text in XAML. |
| `Ui/Secret.cs` | A box for a key, covered until it is shown. |
| `Ui/Choice.cs` | A box to pick from or to type into. |
| `Ui/Hint.cs` | The words inside an empty box. |
| `Ui/Tone.cs` | A line that tells how something went, in the colour for it. |
| `Ui/Dot.cs`, `Ui/Spark.cs` | The state light, and the small line of the last speeds. |
| `Ui/Fewer.cs` | A row that leaves out what has no room. |
| `Ui/TermView.cs` | The terminal's box: it draws the shell's screen, and makes of the keys what a shell reads. |
| `Ui/Flat.cs` | A part that is as high as what stands beside it, and never makes it higher. |
| `Ui/Speakers.cs` | The column beside Quick ask's conversation that says who talks. |
| `Ui/Beside.cs` | A command on a card with its links beside it, or below it when it is long. |
| `Ui/Cells.cs` | Draws the cells of a honeycomb. |
| `Ui/MapView.cs` | The expert map, for any window, in rows or as a disc. |
| `Ui/Arc.cs` | Text along a circle. |
| `Ui/Toast.cs` | The note by the mouse: the microphone is open, the voice says an answer that no window shows, or a screenshot was copied or saved. |
| `Ui/Sign.cs` | An icon on the ring of the honeycomb that floats. |
| `Ui/CombBar.cs` | The honeycomb as a progress bar, for any window. |
| `Ui/CombRain.cs` | The falling honeycomb of the About window. |
| `Ask/AskWindow.xaml` | The Quick ask window. |
| `Ask/AskWindow.Talk.cs` | Its conversation with Basalt, the searches and what is remembered. |
| `Ask/AskWindow.Term.cs` | The terminal beside the Terminal bot: its shell, the cards with the commands of an answer, and what the bot is given of it. |
| `Ask/Marks.cs` | The `` ` `` marks in an answer: which ones are not shown, and which belong to the text. |
| `Ask/Picture.cs` | A picture for a question: from a file, the clipboard or a drop. |
| `Ask/BotsWindow.xaml` | The window for the bots and their memory banks. |
| `Ask/MemoriesWindow.xaml` | The window with a bot's memories, to delete from. |
| `Ask/Memory.cs` | Asking a Hindsight server, handing conversations to it, and deleting facts from it. |
| `Ask/WebSearch.cs` | Searching the web through a SearXNG server. |
| `Terminal/TermSession.cs` | A shell without a window of its own: starting it, typing to it, and ending it with what runs in it. |
| `Terminal/TermScreen.cs` | What the shell shows: the screen, the lines above it, and where the prompt and the last command are. |
| `Terminal/Commands.cs` | The commands in an answer, the ones to warn about, and what the model is given of the terminal. |
| `Server/Server.cs` | Starting and stopping `basalt serve`, as a process or as the service, and asking it. |
| `Server/Crew.cs`, `Server/Probe.cs` | Asking the other servers how they are, and what one answer says. |
| `Server/Speech.cs` | Sending a recording to a speech server, and what it wrote down. |
| `Server/Figure.cs` | Reading one of Basalt's figures. |
| `Server/Discover.cs` | The search for servers on the network. |
| `Server/Service.cs` | The Windows service: running as it, installing and removing it, starting and stopping it. |
| `Server/Options.cs` | Reading and writing the server's option line. |
| `Server/Firewall.cs` | The Windows Firewall rule for sharing. |
| `Models/Model.cs` | A model file: download, check, update, delete. |
| `Models/Catalog.cs` | Basalt's own list of models, and what it recommends for each. |
| `Setup/Updater.cs` | Installing Basalt, updating it, going back. |
| `Setup/Renewal.cs` | A newer BasaltTray: finding it, and putting it in the place of the old one. |
| `Setup/Ear.cs` | This PC's own speech program: downloading it, starting and ending it. |
| `Setup/Mouth.cs` | This PC's own voice: downloading sherpa-onnx and Kokoro, keeping the program new, and reading sentences aloud one after the other. |
| `Setup/Download.cs` | Downloads that resume, checksums, GitHub release files. |
| `Shot/Shot.cs` | A screenshot while it is taken: the picked part, what is drawn on it, and the picture that is made of both. |
| `Shot/Veil.cs` | A monitor's window meanwhile, which shows what the monitor showed. |
| `Shot/Bars.cs` | The two bars by the picked part: the tools, and what to do with it. |
| `Shot/Mark.cs` | What can be drawn on it: lines, arrows, rectangles, words and blur. |
| `Setup/Place.cs` | Which folder is for what, in Program Files and elsewhere, and asking for administrator rights. |
| `Setup/Mover.cs` | The move to Program Files or to any other folder, and updates in Program Files. |
| `Setup/Tools.cs` | Running programs without a window, uv, unzip, and unpacking `.tar.bz2` with Windows' own tar. |
| `Drawing/ExpertMap.cs` | The expert map: which experts glow, how much, and in what order it is drawn. |
| `Drawing/Comb.cs` | The honeycomb: its cells and colours, and how it fills up. |
| `Drawing/AppIcon.cs`, `Drawing/BasaltTray.ico` | The program's icon. |
| `Native/Holders.cs` | Which programs hold the GPU's memory, from Windows' counters. |
| `Native/Grab.cs` | Reading the screen as a picture. |
| `Native/Mic.cs` | Recording from the microphone. |
| `Native/Sound.cs` | Playing sound: the voice, the tests, and the short sounds around listening. |
| `Native/Hotkey.cs` | Shortcuts that work in every program, and fetching and replacing the selected text. |
| `Native/Native.cs` | Windows functions: job objects, links, monitors, the bar's place on the desktop. |
| `Native/Pty.cs` | Windows' console without a window, the pseudoconsole. |
| `Common/Settings.cs` | `settings.json`. |
| `Common/Json.cs` | Reading JSON. |
| `Common/Wording.cs` | A text as a voice can say it: figures, units and signs as words, the sound of words that its word list lacks, and an answer cut into sentences as it comes. |
| `Locale/Lang.cs` | Looking a text up in the language that is set. |
| `Locale/Greek.cs` | The Greek texts. |

### Another language

English is in the code: every text that is shown goes through `Lang.T("…")`, or `{l:T '…'}` in XAML, which looks it up by its English wording. For a new language, copy `Locale/Greek.cs`, translate the second text of each line, and add the language's code in `Lang.Use`, in `Settings.Languages` and in the settings window's list. A text without a translation stays English.

## Author and contributors

Written by Andriopoulos Nikolaos. Contributions are welcome: open an issue or a pull request.

## License

[MIT](LICENSE), © 2026 Andriopoulos Nikolaos and BasaltTray contributors. Basalt and the models have their own licenses.
