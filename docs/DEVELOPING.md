# 🛠️ Developing and publishing Stripher

This guide covers four things, in order: putting the project on GitHub, building it in Visual Studio, testing your build in the game, and publishing releases so other people can install Stripher from the plugin installer.

You need Visual Studio, GitKraken, a GitHub account (`goosemasseuse`), and XIVLauncher with Dalamud.

---

## 🐙 Put the project on GitHub — *one time*

1. **Create the empty repository.** On github.com, click **+ > New repository**.
   - Name: `stripher`
   - Visibility: **Public**. Other people's Dalamud downloads `repo.json`, the icon and the release zip straight from GitHub, which only works for a public repository.
   - Leave "Add a README", ".gitignore" and "license" **unticked**, because the project already has its own files.
   - Click **Create repository**.
2. **Clone it with GitKraken.** **File > Clone Repo**, choose GitHub, pick `goosemasseuse/stripher`, and choose a folder, for example `C:\dev\stripher`. Cloning an empty repository is fine.
3. **Copy the project in.** Unzip `Stripher-v0.1.5.zip` and copy everything inside its `Stripher` folder (including the hidden `.github` folder and `.gitignore`) into `C:\dev\stripher`. Afterwards that folder should contain `Stripher.slnx`, `README.md`, `.github\`, `Stripher\`, `docs\` and `images\`.
   - If you can't see `.github` or `.gitignore`, in File Explorer go to **View > Show > Hidden items**.
4. **Commit and push.** In GitKraken, the files show up under **Unstaged Files**. Click **Stage all changes**, type a message such as `Initial commit`, click **Commit**, then **Push**. If GitKraken asks which branch to push to, use `main`.
5. **Check the build ran.** On github.com, open the repository's **Actions** tab. A **Build** run should start and turn green after a few minutes. That proves the project compiles on GitHub's machines.

**Licence:** the project is MIT-licensed (see `LICENSE` in the repository root), so anyone may use, change and share the code.

---

## 🏗️ Build in Visual Studio

1. **Make sure Dalamud's files are on your PC.** The build reads Dalamud's DLLs from `%AppData%\XIVLauncher\addon\Hooks\dev\`. Run the game with Dalamud once and that folder normally exists.
   - Check it: press `Win + R`, paste `%AppData%\XIVLauncher\addon\Hooks\dev` and press Enter. You should see a folder full of files including `Dalamud.dll`.
   - If it does not exist, download <https://goatcorp.github.io/dalamud-distrib/latest.zip> and extract its contents into that folder. GitHub's build machines do the same thing.
2. **Open the project.** In Visual Studio: **File > Open > Project/Solution**, then pick `C:\dev\stripher\Stripher.slnx`.
3. **Pick Release.** In the toolbar, change the dropdown that says **Debug** to **Release**. Debug works too, but Release matches what gets published.
4. **Build.** Press `Ctrl + Shift + B` (or **Build > Build Solution**). The **Output** window should end with `Build succeeded` or `1 succeeded`.
5. **Find the result.** The plugin is at:
   `C:\dev\stripher\Stripher\bin\x64\Release\Stripher.dll`
   Next to it are `Stripher.json` and `images\icon.png`. The `Stripher\` subfolder holds `latest.zip`, which is the exact file that gets published.

If Visual Studio says it can't open `.slnx` files, update it via **Help > Check for Updates**. `.slnx` needs Visual Studio 2022 17.13 or newer.

---

## 🧪 Test your build in the game — *dev plugin*

1. **Disable the other copy first.** Dalamud can't load two plugins with the same name. If you installed Stripher from the repository (see *Publish a release*) or had an older dev copy, disable it in `/xlplugins`.
2. `/xlsettings` > **Experimental** > **Dev Plugin Locations**: add `C:\dev\stripher\Stripher\bin\x64\Release\Stripher.dll`, click **+**, then **Save and Close**. Remove any old paths, such as the one you used for the test zips.
3. `/xlplugins` > **Dev Tools > Installed Dev Plugins** > enable **Stripher**.
4. After each rebuild, turn it off and on there to load the new DLL. You don't need to restart the game.

Your settings are kept between rebuilds.

---

## 🚀 Publish a release — *every time players should get an update*

Players install from `repo.json`, a small file at the root of the repository that Dalamud reads. You never edit it by hand: the **Release** workflow writes it for you whenever you push a version tag.

1. **Bump the version.** In Visual Studio, open `Stripher\Stripher.csproj` and raise the `<Version>` number, for example `0.1.5.0` to `0.1.6.0`. Dalamud only offers an update when this number goes up.
2. **Commit and push** the change in GitKraken.
3. **Tag the commit.** In GitKraken, right-click that commit in the graph, choose **Create tag here**, and name it `v` plus the version, for example `v0.1.6`. Then right-click the tag (left panel, under **Tags**) and choose **Push v0.1.6 to origin**.
4. **Watch it run.** On github.com > **Actions**, a **Release** run starts. When it's green:
   - **Releases** (right-hand side of the repository page) has a new release with `latest.zip` attached.
   - `repo.json` on `main` has been updated by `github-actions[bot]`.
5. **Pull that commit.** In GitKraken, click **Pull** so your local copy has the updated `repo.json` before you change anything else.

The first release is what creates `repo.json`, so the install URL below only works after step 4 has run once.

---

## 📦 How players install it

Share these steps (they are also in the README):

1. `/xlsettings` > **Experimental** > **Custom Plugin Repositories**: paste
   `https://raw.githubusercontent.com/goosemasseuse/stripher/main/repo.json`
   then click **+**, tick **Enabled**, and **Save and Close**.
2. `/xlplugins` > **All Plugins** > search **Stripher** > **Install**.

After a new release, players get the update through the plugin installer as usual. GitHub can cache `repo.json` for a few minutes, so an update may take a short while to appear.

**Your own setup:** use either the dev plugin (see *Test your build in the game*) or the repository install, not both at once. To test exactly what players get, disable the dev plugin and install from the repository.

---

## 🖼️ Changing the icon

Replace `images\icon.png`. It must be **square** and at most **512×512**; Dalamud rejects anything larger. It reaches players from the `main` branch (`IconUrl` in `repo.json`) as soon as you push it. Dalamud keeps icons in memory until the game restarts, so you can either restart or use `/xldev` > **Plugins > Clear cached images/icons**.

---

## 🧩 Adding a template setting

Stripher codes (template sharing) and **Duplicate** copy a template through `Core/TemplateShare.cs`, which reads every public property of `StripTemplate` and the objects it holds. So a new template setting is shared and duplicated automatically: just add it as a property. Mark it `[NotShared]` only when it belongs to this player rather than to the strip routine (like the automation links, the template's folder, or gil saved in a pot). If the setting points at a consent policy, also add it to `Configuration.PolicyReferences()` and to `PoliciesUsedBy` / `ImportTemplate` in `Windows/ConfigWindow.Share.cs`, so the policy travels with the code.

---

## 🔧 If something goes wrong

- **The Build or Release run is red:** open the run on github.com, click the failed step, and copy the last red lines.
- **The Release run fails at "Update repo.json":** check **Settings > Actions > General > Workflow permissions** on github.com and select **Read and write permissions**. The workflow already asks for that permission, but an account-level setting can block it.
- **The tag already exists:** delete it in GitKraken (right-click the tag > Delete, including on origin), and on github.com delete the release with the same name, then tag again.
- **Players don't see Stripher in the installer:** open the `repo.json` URL in a browser. It should show a list with one entry. If it shows "404", the first release hasn't run yet or the repository is private.
- **The official Dalamud plugin repository** (the main list, not a custom repository) has its own submission process and an AI-usage policy that requires disclosure. That's a later step if you ever want it: <https://dalamud.dev/plugin-publishing/submission>.
