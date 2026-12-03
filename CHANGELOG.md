# Changelog

All notable changes to Avistry. Versions follow [Semantic Versioning](https://semver.org):
`MAJOR.MINOR.PATCH`. While the version starts with `0.`, it is a test build and things may still change.

How this file works: every pull request adds a line under `## [Unreleased]`. When we release, the script
`.github/scripts/changelog-release.mjs` turns that section into the new version, and the GitHub release shows it as
the release notes.

## [Unreleased]

## [0.4.0-beta.3] - 2026-12-03

### Highlights

- **Compare and restore avatar changes.** Link the camera across two previews, try poses and animation frames, and choose what to restore from a named checkpoint.
- **Check outfit fit and PC/Quest differences.** Try outfit weights and expression combinations, compare platform menus and outfits, and inspect a locally processed avatar with NDMF.
- **See texture memory update and find what to fix.** Performance refreshes after edits and texture reimports, with Thry's texture-memory estimate when installed. Expand a fix row to read the advice and select the counted objects in the Hierarchy.
- **Review shader edits with the AI helper.** Inspect the settings on an installed Poiyomi shader, approve changes to a material copy, and search official VRChat avatar guidance.

### Changes

- **Clickable Performance rows.** Rows with recorded contributors show up to eight links and a count for the remaining objects. Mesh rows link the renderers included in that metric.
- **Poiyomi and VRChat reference for the AI helper.** Browse installed shaders and settings, review edits that apply to a new material, and search official avatar guidance from Unity.
- **Community tool integration.** Modular Avatar labels match the generated menu, VRCFury reads authored toggle targets, and grouped Play Mode testers are detected. lilAvatarUtils opens on the selected avatar, and the AI helper uses the same Thry texture reading as Performance.
- **Faster and more accurate checks.** Texture imports skip tool discovery, Performance defers material and tester diagnostics, and shader texture slots use cached property lists. Compatible NDMF previews reuse stationary frames. Quest shader checks use the VRChat SDK list, and optimizer advice accounts for which textures and meshes the installed tools can change.
- **Shader-aware texture picking.** lilToon uses the material's selected UV set, and Poiyomi 11 respects UV tile discard, including on locked shaders.
- **Faster avatar editing and checks.** Connected Fill uses less memory on large textures. Animations & Toggles repairs renamed bindings faster, and Asset Usage skips unrelated animation curves. Performance, Before you upload, and batched AI helper reads do less duplicate work.
- **Lighter editor panels.** The module launcher and update history avoid work on repeated repaints, and What's New prepares its text when opened.
- **Performance refresh.** Refresh after Inspector edits, asset changes, and Undo or Redo. With Thry installed, the texture-only VRAM estimate updates with the panel for the active build target.
- **AI helper avatar tools.** Inspect scene objects, renderers, blend shapes and clip bindings by ID. Review activation, renderer and blend-shape changes together and preview them on copies before applying.
- **Avatar workbench.** Compare avatar versions with a linked camera, try poses and animation frames, and save named checkpoints with selective restore.
- **Outfit assets.** Save shared colour roles, review where avatar assets are used, and queue PNG exports with unique destinations.
- **Motion and outfit fit.** Compare PhysBone settings in Play Mode, preview an outfit with its skin weights or without them, aim eyes at a target, and test expression combinations.
- **PC and Quest.** Compare platform menus, parameters and outfits, review changes and texture fixes, and inspect locally processed previews and outfit costs.
- **Preview tools.** Check likely clothing intersections, reopen notes with the same framing and pose, and save thumbnails, transparent images, comparisons and turntable frames.
- **Helper plans.** Review before and after values for switch settings and menu names, approve individual steps, and review or undo the last run.

## [0.4.0-beta.2] - 2026-12-02

### Highlights

- **An AI helper that asks first.** If you turn it on, the AI helper can work across all of Avistry: switches, menu, pieces, layers, performance and the upload check. It asks before it saves, sees a picture, makes files for your avatar or changes a community tool, every step is one Ctrl+Z, you can preview, plan or trial its work first, and it never changes anything you mark hands off.
- **Knows what your tools do at upload.** Avistry now says what each community tool does to your avatar at upload, in build order. Performance, Before you upload and Animations & Toggles count what Avatar Optimizer, d4rk Avatar Optimizer, VRCQuestTools, Modular Avatar and VRCFury will do, and warn when two tools clash or one is turned off.
- **Fix it in one click.** Add Avatar Optimizer, cap a texture at upload, test a switch in Play mode or give a lilToon copy a new style. Each one asks first and is one Ctrl+Z step.
- **Open the tool you need.** A community tool's own window opens from Avistry where it has one, already on your avatar for Thry's VRAM and the NDMF Console. A tool that is installed but does not load shows as **Not working**, with the package it needs.

### Feature drops

**AI helper**

- It can now work across Avistry. It can pick the avatar, read and change switches and the menu, make a new switch and try one, and read the performance rank and the upload check. It can select pieces with a magic wand, lasso, box, bone or colour, draw patterns and shapes as layers, place pictures and run several steps as one batch: one Ctrl+Z takes back its edits (files a step made stay).
- It can read several things at once, reuse one step's result in the next, and gets the nearest valid names when it makes a mistake. It can audit the whole avatar, plan fixes towards a performance rank, and check Quest readiness, menu memory and switch conflicts. It can also apply ready-made looks and keep your avatar's palette, your own names for parts, notes about your avatar and a short journal.
- What it does without asking is shown in the AI helper window's Safe by design card: look, select pieces, recolour and change layers, each one Ctrl+Z step. Before it makes Avistry's own files for an avatar (working copies of the menu, value list and animator, new switches, notes and the pictures it makes for patterns and shapes), it asks once. **Allow until Unity closes** stops it asking again for that avatar. Your originals are never changed.
- To see a texture, or a numbered map of the pieces, it asks with **Allow once** or **Allow until Unity closes**. No picture is sent to the AI service until you allow it.
- When it asks you to approve something, Avistry opens its window if it is closed, so the Allow, Apply, Skip, Run or Cancel buttons are there to click. The banner and the working cover also show in Animations & Toggles, Performance and Modules.
- While it works, a cover shows what it is doing. **Let me edit** pauses it for 30 seconds so you can work, and **Let it continue** lets it go on. Layers and switches it just changed get a small "AI" mark for 30 seconds. With **Follow the helper** on in the AI helper window, Avistry shows the tab or list it is working in.
- You can check its work three ways:
  - **Preview:** shows its steps already applied. **Apply** keeps them and **Skip** takes them back.
  - **Plan:** lets you untick steps first. **Run** does the rest as one Ctrl+Z step, and **Cancel** runs nothing.
  - **Trial:** shows a "Trial · N changes" strip with **Keep all** and **Discard**.
- The AI helper window has **Go back to here** next to older steps. After you confirm, it takes back that step and every helper step after it. A "Notes for (avatar)" row with **Show notes** selects the notes file.
- **Hands off.** Right-click a layer or switch, or use the Limit card's ⋯ menu for the selected pieces, and choose **Hands off for the AI helper**. **Let the AI helper change this** turns it off again. Layers show a red **Lock** mark and switches show **Locked**. The helper can read them but not change them, so it cannot rename or move them in the menu or run Checks fixes on them. Layers it adds or masks never include hands-off pieces, even after you approve a request.
- It follows the Layers panel's rules: a gradient placed on the model can't be limited to pieces, so the helper refuses that the same way.
- It can fix the Checks finding for animated material settings that stop working because the material was locked without them.
- Its replies hide more of your local folder paths, including folder names with spaces and paths inside longer results. If it sends too many changes too quickly, it is asked to wait. A batch counts as one change.

**AI helper and community tools**

- It can list the installed tools and what they do on your avatar, explain them and read what happens at upload. It can also open their windows and add, change or remove these components:
  - Avatar Optimizer: Trace and Optimize, Max Texture Size, Remove Mesh By BlendShape, Merge Skinned Mesh
  - d4rk Avatar Optimizer: its component and settings
  - VRCQuestTools: Avatar Converter Settings, Platform Target Settings, Platform GameObject Remover, Menu Icon Resizer, Mesh Flipper, Material Swap
  - Modular Avatar: Merge Armature, Bone Proxy, Shape Changer, Parameters
  - VRCFury: Anchor Override Fix, Bounding Box Fix, Show In First Person
- Before it adds, changes or removes a tool's components on an avatar, it asks once with **Allow until Unity closes**, which covers that avatar and that tool. Each change is one Ctrl+Z step.
- These ask you every time: running Modular Avatar Setup Outfit, setting up VRCQuestTools for Android, adding a Play tester and starting a Play test.

**Community tools and Modules**

- **Open** on a ready tool opens the tool's own window: Thry's VRAM, the NDMF Console, Modular Avatar's info, Poiyomi's materials list, d4rk Avatar Optimizer's settings, lilAvatarUtils, Av3Emulator's settings or VRCQuestTools Setup.
  - Thry's VRAM and the NDMF Console open already showing your avatar. For other tools, Avistry selects the avatar first where the tool needs it.
  - The download page moves to the row's menu as **Open download page**.
  - If a tool's menu has another name, a message tells you where to look.
- A tool that is installed but does not load shows as **Not working**, with the package it needs, in its tooltip, in Unity Search and in Before you upload. On Performance cards it shows **Fix (tool)**, which opens its page.
- Each tool's tooltip shows the version you have, the one Avistry was checked with and what the tool does to your avatar at upload. The row shows **Newer than checked** or **Older than checked**; in More options it shows **On this avatar** or, for Play testers, **In this scene** instead.
- In More options, the card says how many tools are found and how many are on this avatar, and a filter shows only the ones on this avatar. One line under the list names the worst tool clash and links to Before you upload.
- Performance can now add a component to your avatar when you press **Add**, so Modules lists it as **Changes on your click** instead of read-only. Modules that act on your avatar say "Changes your avatar only when you press a button" instead of "Edits copies, never your originals", in all four languages.

**Performance**

- "Handled at upload" now appears only when the optimiser's own setting covers that count. Otherwise the card says which setting is off.
- When Avatar Optimizer (or else d4rk Avatar Optimizer) is installed but not on the avatar, a fix card offers **Add**. It asks first, puts the optimiser on the avatar root and is one Ctrl+Z step. The component stays in your scene and is not uploaded. It shows only where the optimiser does that job.
- After you pick a size under **What if every texture were**, a texture row's menu has **Cap at upload instead…**, which adds Avatar Optimizer's Max Texture Size. It asks first, is one Ctrl+Z step and leaves your files untouched. The texture estimate counts the cap and shows the size you get at upload.
- When VRCQuestTools will convert the materials, the Quest shader card says how many it turns into Quest materials at upload and drops to the bottom of the list. When the project is not on Android yet, the card tells you to switch the build target. If VRCQuestTools is not set up yet, the card shows a **Set up** button.
- **Android:** when VRCQuestTools converts the avatar at upload, the Android PhysBone, collider and contact counts use what it keeps. The header says "Android after VRCQuestTools".

**Before you upload**

- New rows, shown only when they apply:
  - two d4rk Avatar Optimizers, which stop the upload
  - Avatar Optimizer and d4rk Avatar Optimizer on one avatar
  - d4rk Avatar Optimizer's Apply on upload is off
  - NDMF's Apply on Build is off (the row names the tools that will not run and how many Modular Avatar switches go missing)
  - VRCFury's Enable for uploads is off
  - Gesture Manager and Av3Emulator both on in the open scenes
- Most of these rows have a **Select** button that selects the objects involved.
- The missing-scripts row names a tool that does not load as the likely cause. When no scripts are missing, a Good to know row says which tool is installed but not working, what it needs, and has a **Show** button.
- The Quest shader row knows about VRCQuestTools. When VRCQuestTools will convert the materials, the row moves to Good to know. It says when Platform Target Settings keep the avatar on PC, has **Set up in VRCQuestTools** in its menu, and notes when VRCQuestTools is set up but the project is not on Android yet.
- In More options, an **At upload** card lists what each installed tool does to your avatar when you upload, in build order. It notes where the order is not known and has an **Open NDMF Console** button.
- A row warns about unlocked Poiyomi materials that only the Sitting, T-Pose or IK Pose animations swap in, because they show pink in VRChat.

**Animations & Toggles**

- Modular Avatar switches now say which objects and how many shape keys they change. A VRCFury global value now shows on its switch.
- The menu memory meter adds an estimate of what Modular Avatar and VRCFury add at upload, and its pop-up lists those items. Checks warns when that estimate goes over 256 slots.
- New checks:
  - an animation that moves a shape key which a Modular Avatar Shape Changer deletes at upload
  - a Merge Animator whose Write Defaults differ from the avatar's (it tells you to tick Match Avatar Write Defaults)
- In More options, the menu of a switch that Modular Avatar or VRCFury builds at upload offers **Test in Play mode…**. It asks first and adds Gesture Manager or Av3Emulator as a new object at the top of the scene, outside your avatar, only if the scene has none; delete that object to remove it. It warns when NDMF or VRCFury is turned off in Play mode.
- Modular Avatar switches also offer **Try in Modular Avatar**, which opens Modular Avatar's Reaction Debugger. It works only with the Modular Avatar version Avistry was checked with.

**Textures**

- Saving an edit of a locked Poiyomi material leaves the new copy unlocked, and the save question says so. Your original stays locked, and Poiyomi locks the copy again at upload. If Avistry cannot unlock your Poiyomi version, the copy stays locked and the save question tells you to unlock it in the Poiyomi inspector.
- The Notes row in Pick says when Avatar Optimizer caps a texture at upload, and to what size.
- In More options, an Avistry copy of a lilToon material can take a **lilToon style** from lilToon's own presets. It asks first, changes only colours and effect settings, and is one Ctrl+Z step. Presets that need another shader or would replace your texture are greyed out, with the reason.
- The Saved card says when VRCQuestTools will build the Quest version from the saved material. When VRCQuestTools has its own settings for the original material, a warning tells you to add the new copy there too.

**Unity Search**

- `av:` finds the community tools, shows whether each is Installed, Missing or Not working, and what it does at upload. Opening a result goes to the tools list, and **Open the tool** opens a ready tool's own window.

### Fixes

- Fixed d4rk Avatar Optimizer and lilAvatarUtils not being found when installed, and Poiyomi not being found when it was imported into Assets without a package.
- Fixed Checks reporting values that Modular Avatar Parameters (with their prefixes) or VRCFury create at upload as missing from the value list or the controller.
- Fixed "Show in Checks" links from Before you upload, Overview and the AI helper not highlighting the right check.
- Fixed **Add** buttons (new mask, add to the selection, templates) showing the word for the Add blend mode in Japanese, Korean and Simplified Chinese.

### Compatibility

- Avistry runs in the Unity 2022.3 Editor. The avatar features need the VRChat SDK.
- All community tools are optional: Modular Avatar, NDMF, VRCFury, Poiyomi, lilToon, Avatar Optimizer, d4rk Avatar Optimizer, VRCQuestTools, lilAvatarUtils, Thry Avatar Performance Tools, Gesture Manager and Av3Emulator. Avistry finds them when they are installed and never installs them for you.
- This pre-release is on the Dev channel. VCC shows it only with "Show pre-release packages" on, and stable users stay on 0.3.0 until the next stable version.
- Saved edits and drafts from 0.3.0 and 0.4.0-beta.1 still open. Your original files are never changed.
- The AI helper is optional and off until you turn it on. It needs MCP for Unity 10.x; everything else works without it.
- Japanese, Korean and Simplified Chinese cover every new window, button, message and tooltip in this pre-release.

## [0.4.0-beta.1] - 2026-12-01

### Highlights

- **Animations & Toggles.** See every switch, slider, pick-one set and menu item on your avatar, hide or bring them back, make new ones and catch broken ones before you upload. Your originals stay unchanged.
- **Performance.** See your PC and Android rank, what costs the most and which tool fixes it, with one card per problem. It only reads your avatar.
- **One calm layout.** Every window shares one top bar, short verdict lines, closed detail cards and one **More options** switch that shows every setting.
- **Updates inside Unity.** Pick Stable or Dev, read What's new, install with a checked download and go back if something goes wrong.
- **Before you upload.** One page gathers unsaved texture edits, broken switches and menus, a Very Poor rank and missing scripts, with a button to each fix.
- **Recolour a whole outfit and keep colour versions.** Save a recolour as its own material, wear any saved version and turn a shader recolour into a layer for Quest.

### Feature drops

**Modules and navigation**

- Open **Tools/Avistry/Modules** to see Avistry's modules with what each one touches, an On/Off switch and an Open button. It also lists the community tools Avistry works with (Modular Avatar, NDMF, VRCFury, Poiyomi, lilToon, AAO and others) with their installed version, or the package id to add.
- Five "What do you want to do?" buttons open the right page: change a colour, add a clothing switch, make the avatar lighter, fix or paint a texture, or check before upload.
- Every window has one top bar with Back and Forward (Alt+←, Alt+→, the mouse side buttons), a switcher between Textures, Animations & Toggles, Performance and Modules, More options and a settings gear. The gear opens the language, keyboard shortcuts, glossary and skill tree, online guide, AI helper, updates and Report a problem from any module. Textures can show the other modules in the same window.
- Alt+1, Alt+2 and Alt+3 jump between Textures, Animations & Toggles and Performance. Right-click an avatar in the Hierarchy for **Show switches and toggles**, **Check performance** and **Before you upload**, and right-click a part for **Edit textures in Avistry**. Right-click a texture for **Find parts using this texture**.
- The avatar you pick is shared by every module and remembered after a restart. The avatar chip in the top bar switches avatar, follows your selection or selects the avatar in the Hierarchy. It picks the only avatar in the scene by itself, numbers avatars that share a name, stays as an icon in narrow windows and tells you to add the VRChat SDK when no avatars can be listed.
- Click a texture, material, part or saved file name to select it, double-click to open or frame it, right-click for more. Edit in Textures buttons on Animations & Toggles material rows and checks, and on Performance texture rows, open the right part.
- Search Avistry from Unity Search (Ctrl+K, then `av:`) for pages, lessons and your avatar's switches, or use **Tools > Avistry > Search**.
- Animations & Toggles and Performance are greyed in the Tools menu when switched off in Modules.

**Animations & Toggles**

- Open it from `Tools/Avistry/Animations & Toggles`. Overview lists every switch, slider, pick-one set and menu item grouped by what it does, with the menu path, the material and the menu memory each one uses. A one-line header names the avatar and counts switches once. Rows say why Hide or Try is greyed out and when part of a switch is broken. "Runs by itself (not in the menu)" marks things Avistry does not put in the menu.
- Tabs are Overview, Menu, Checks and Create. More options adds menu items and one collapsed card.
- **Hide from menu** and **Bring back** work on switches and sliders. Avistry works on copies of your menu, value list and animator files, repoints the avatar to them under Undo and leaves your originals unchanged. Hiding every item in a folder takes the folder with it, and **Bring back all** is there for hidden ones.
- Pick several switches with Ctrl or Shift click (or Select… in the tools menu) and hide or bring them back with one question and one Undo step.
- **Remove completely…** shows a plan dialog first, then removes the menu item, its value and the animation layers only that switch uses, inside the copies. It never deletes assets or parts.
- **Settings** on a row changes what a switch starts as, whether it is remembered between worlds and its menu name, on Avistry copies only.
- **Try** plays an existing switch, slider or pick-one on your avatar without Play mode and puts everything back when you press Stop.
- The **Materials** view shows which material properties animations change. **Fix sliders** repairs Poiyomi materials locked without the properties an animation needs.
- The **Menu** tab shows every item with its icon. Rename (or use a suggested name for an unnamed item), Move up and Move down are always there; Set icon… and Move to folder are under More options. Your original menu files stay as they are, and it can be undone. An optional **Icon** picture can be set when you create a switch, and pictures over 256 px get a note.
- **Checks** find broken menu items, full menu pages, missing animator references and a value list that is over the menu memory limit. They also find an animation that points at a part or shape key the avatar no longer has, a layer that starts at weight 0 so its switch never runs, a value with different types in the value list and the controller, a value the controller lacks, two menu items with the same name and a switch whose states animate nothing. A switch behind a layer at weight 0 stays yours instead of being filed under "Masked layers".
- Checks offer a **Fix** where a safe repair exists: add a missing value to the value list or the controller, set a layer's weight to 1, remove a repeated value, remove a folder that has no page, or point an animation at the part you renamed. Each fix asks first, works on Avistry copies and can be undone with Ctrl+Z.
- When the shared-slot bar in Checks turns orange, "See what uses them" lists the biggest users, and says that hiding a switch does not free its slots. A **Clean-up** list shows the Avistry copies in your project. It lists files and never deletes them.
- **Create** has four numbered steps for a new switch or slider: show and hide parts, outfit pick-one set, colour slider, glow, shape slider, fade, colour switch from saved versions and size slider. It can record your edits, test them without changing assets, and writes Modular Avatar components when installed or Avistry's own copies when not. A new "hide or show" switch starts the way the part looks in the Scene, is named after the part and warns when the menu page already has an item with that name.
- After Create makes a switch, **Try it** and **Show in Overview** let you see it work straight away.
- Right-click a part in the Hierarchy and choose **Avistry > Make a switch for this**. With several parts, make one switch for all of them or one switch each, in one Undo step.
- Results (hide, bring back, settings, create) show as a toast with an Undo button while that step is still the newest. The window follows the avatar you picked in another module and shows clear messages when no avatar is found or the module is switched off.
- Other modules can open Checks on the exact row, even when several rows share a problem, or on the menu memory list.

**Performance**

- Open it from `Tools/Avistry/Performance`. It shows PC and Android rank, texture memory, animator cost, a rough runtime estimate and one card per problem that points to the tool that fixes it. Cards say when Avatar Optimizer, d4rk or Modular Avatar already handles a count at upload and lower their priority. It only reads your avatar.
- Counts bounds size, particles, trails, line and trail renderers, cloth, physics colliders and rigidbodies. Contacts, VRChat constraints and PhysBone collision checks are counted correctly, so the rank no longer says Excellent when the avatar is really Poor.
- **Android** follows VRChat's rules: lights, audio, cloth, colliders and rigidbodies show as removed on Android and no longer make it Very Poor, and Unity constraints are not counted there. A list shows materials that need a Quest shader and how much VRChat removes. Android is shown first when your project's build target is Android.
- The **Aim for** choice (Good, Medium or Poor) lists exactly how much each count must drop, per platform, with a done tick. It also shows what changed since your first measurement, with a Reset button, and tooltips say how far each count is from the next rank.
- A **Heaviest parts** list shows triangles, material slots, bones, extra slots, parts that are hidden now and the switch that shows them. Select buttons on rank rows and tips pick the lights, particle systems or PhysBones that cost you, and a list shows the most expensive PhysBones.
- The **What if every texture were** menu shows texture memory at 2048, 1024 or 512 without changing any file, and says whether that meets your goal.
- The menu memory card uses plain words and links to the list of what uses it. The Read/Write card can select the model files. Tool buttons wrap in narrow windows, and Open Modules opens the module list.

**Before you upload**

- Open it from `Tools/Avistry/Before you upload`. It gathers unsaved texture edits, broken switches and menus, a Very Poor rank and missing scripts into one list, with a button to each fix. It checks as soon as it opens, only reads your avatar and changes nothing. Warnings about your switches and menu sit under Worth fixing and jump to the matching check.
- It treats the Android rank as something to fix first only in an Android project, says why a rank is low, counts materials that need a Quest shader and says when Animations & Toggles or Performance is switched off. A "Before you upload…" link also appears after saving a texture.
- Its icon in the module switcher shows a cross while something needs fixing first.

**Updates**

- Open **Updates** (`Tools/Avistry/Updates…`, or Updates… in the module switcher) to pick Stable or Dev, read What's new, see a version list, and skip a version or stay on the one you have. Buttons name their version. Dev builds are named `X.Y.Z-dev.N` and show a DEV chip. Pre-releases such as this one are on the Dev channel.
- Install updates from inside Unity. The download is checked against its published SHA-256, a backup is kept in `Library/Avistry/Backups/`, and you can go back. `vpm-manifest.json` is kept in step so VCC and ALCOM agree. Avistry refuses to replace a copy that comes from Git, a registry, a file, a junction or the Assets folder, and tells you how to update it instead.
- If an update does not load after Unity reloads, Avistry offers to go back to the version you had.
- Automatic installs are optional and off by default. Stable takes small fixes; Dev takes newer builds. A downgrade or a switch of channel always asks first.
- **Add Avistry to VCC** hands the version list to VCC or ALCOM through a `vcc://` link. You confirm there; Avistry changes nothing in VCC itself.
- The update check reads the public version list on the Avistry website instead of the GitHub API, so there is no rate limit. Update checks are still off until you turn them on. A failed check is not retried every time a window opens.
- A What's new button on the update banner shows in the normal view too.

**Textures: Pick and Limit**

- Pick is one Part card with one part dropdown, one **Open a saved edit** menu and one-line banners. The tab strip is Pick, Recolour, Limit, Paint, Layers and Save, with badges and a single Next button.
- The empty Pick tab offers the only avatar in the scene, asks which avatar when there are two to four, and lists the parts of the avatar picked in another module (up to six part buttons). It notes when the part you are editing is on a different avatar than the other modules show.
- **Recent parts** lists parts per project, with Pin and Remove.
- Copy settings, Check materials, Add a mask, Flatten decals, Make maps and Face shadow open as small cards in their home tab. Pick hints once when a texture has decals to flatten or a face that can get a face shadow map. Image-setting problems come before the fix, with **Fix all (N)** only for several.
- The "New to Unity?" strip is now a one-line banner you can dismiss.
- The Limit tab is one card with Click, Box and Lasso, a More menu, Everything and Nothing, a Refine menu and Paint selected. Ctrl+A, Ctrl+Shift+A, Ctrl+I and + / - work here.
- **By bone…** picks the pieces that move with an arm, the head or any bone, with a weight slider and a live piece count. Add other side and Put it in the texture say why they are greyed out when you hover them.
- **Add other side**: select the left glove once and one click also selects the matching piece or faces on the other side of the mirror plane.

**Textures: Paint and Layers**

- Paint has an always-visible tool row, a Painting on row and calm Colour and Brush cards. Brush list, shapes, saved brushes and palettes sit in two pop-up pickers. Mirror, Smooth joins, On the model, Spotlight, Lock alpha and Paint area are one strip. Spotlight and Mirror show only on the Paint tab and the Scene bar.
- Painting on the model shows which layer your stroke lands on. A Layer row on the Scene bar switches layers or starts a new one, and the hint says when the next stroke will make a new layer.
- Shift+click draws a straight line from the end of your last stroke, on the texture or on the model. Space-drag pans the texture view. Keys 1 to 0 set brush strength, and X swaps the two colours.
- Layers has one **Add layer** menu and one **Layer ⋯** menu (also on every row and on right-click), and a calm layer list. Right-click a layer for rename, duplicate, delete, merge down, clip, limit to selected pieces, opacity and mask. Alt+click an eye to show only that layer, double-click a name to rename it, drag to reorder, and use Ctrl+D and Delete on the selected layer.
- One collapsed settings card keeps Blend and Opacity in view. Limit, mask, clip and channels sit in a closed Mask and limit section.
- Drop a picture from the Project window onto the texture to place it as a sticker where it lands. Ctrl+Z removes it.
- The canvas toolbar is View, Compare and History. The status bar has a zoom menu (Fit, 100%), and in a narrow window the footer keeps the texture size and zoom. History is a pop-up with Undo and Redo. It shows step names in your language and survives a script reload.
- The Scene view bar has three modes: Limit, Recolour and Paint. Paint shows the tool row, layer, colour, brush and size; Limit has a short tool row with a More menu; Recolour is scope and sliders with a link to the panel.
- Layers you have not saved are kept in the project's Library folder while you work and offered back as **Recover** on the Pick tab ("Unsaved layers from <time> on <part>") if Unity crashes or closes. Switching to another part with unsaved layers offers **Keep as draft**, and Pick offers the draft back when you return to that part.
- Press F1 for keyboard shortcuts. The sheet is updated, including Alt+1, Alt+2 and Alt+3.

**Textures: Recolour and Save**

- Recolour is one card with a scope choice (Everything, Pieces, Whole outfit, Match another material), one Notes row, a single Keep changes / Put it in the texture row and a closed Affects card under More options. A set of pieces is a colour group (New group, Which group), so it no longer clashes with Part.
- **Whole outfit** recolours every material except skin and eyes (found by Poiyomi Skin lighting and by name). Skipped rows are tagged skin or eyes and can still be ticked.
- **Save as colour version** keeps your recolour as its own material (`Name_ats`) and leaves the original materials untouched. The **Colour versions** list shows the original and every saved copy, with a Wear button to put one on the avatar. Ctrl+Z or the toast's Undo takes each step back. After saving, Create opens with a ready colour switch (one swap per material slot, starting on), asks before it replaces what you had started, and works with Modular Avatar too.
- **Put it in the texture** turns a shader recolour into a layer, so a saved PNG carries it to Quest and to people who block custom shaders. It says when the match is only close.
- Notes in Pick and Recolour appear when a menu item changes the material you are editing, and Save warns when a menu item swaps that material for another.
- Save is one Save button with problems as one-line banners, a Saved card with Before you upload, Keep editing and a menu, and a closed More ways to save card for quality, drafts, style packs and extra maps (ambient occlusion, normal map, face shadow). After saving, **Change these layers** reopens the saved layers and **Use the original again** puts the original material back on your avatar. The save question says how much texture memory the new picture adds, and when the original stays in memory because other parts still use it.
- Face shadow, Decals and Quick material show an **Unlock** button on a locked Poiyomi material instead of a note. In Face shadow, unlocking carries straight on to applying the map.
- Reset recolour, Tint and saving now show an Undo button on their message.

**Learning and languages**

- Six new skill tree lessons cover Upload check, Performance rank, fixes, details, cost and deep checks. The Avatar setup tier goes from 8 to 14 lessons and the total from 65 to 71. Lessons tick off when you open a module, make or hide a switch, run the checks or measure your avatar, and Show me opens the right page.
- Japanese, Korean and Simplified Chinese cover every new window, tooltip and lesson, and many existing labels were reworded to match (for example More options).
- Avistry offers once to switch to Japanese, Korean or Simplified Chinese when Windows uses that language but Unity is in English.

### Editor and performance

- Every window opens in the calm view. One shared **More options** switch in each top bar shows every setting and tool. It replaces Simple/Advanced and Technical details, and help now lives in tooltips.
- Toasts have an Undo button for actions you can undo, wait while the mouse is over them, and clicking one selects the file it names.
- Messages that need no decision now show in the window instead of a popup: update results and problems, error reports (with Review report and Open Console), Find parts and the AI helper's details. Automatic update checks never open anything.
- Delete layer, Clear paint and Delete layer mask no longer ask first. A message with Undo brings that exact edit back. Confirmations before saving, replacing files, changing materials, updating or anything Ctrl+Z cannot undo stay.
- The window title shows "●" while layers are not saved and "(dev)" on a Dev build.
- Show in Animations & Toggles and Fix in the texture notes open in the same window, unless another window already shows Animations & Toggles.
- The support report now includes the channel, install source, VRChat SDK version and community tools. **Open GitHub issue** fills in the version, Unity version and channel.
- The Settings menu has the Avistry version, Updates and versions…, What's new and Report a problem….
- The promise changed: Avistry adds no runtime script or component of its own. The Textures module adds nothing to your avatar, and Animations & Toggles changes your avatar only through copies you asked for.
- Less lag in the Scene view, while dragging the custom mirror plane, when switching tools and when reading bone and blend shape counts. The progress bar while Avistry finds the mirror plane, the console line after an update and repeated missing-translation and missing-UV warnings are gone (a missing UV channel shows once per part as a message).
- The AI helper's "switched off" hint now points to Settings.
- Website: Pre-releases and Dev builds appear in their own closed "Dev builds" group on the Download page. The latest version, download buttons and banners always show the newest stable release. The VPM listing keeps every published version.

### Fixes

- Fixed a merge preview freeing cached layers still in your edit, the Save tab hiding its Save button when its notes were folded, Finish recolour saving every asset instead of only the recoloured materials, "Start from selected pieces" switching itself off with no pieces selected, language switches not refreshing channel and UV notes, and duplicated layers getting an untranslated "copy" name.
- Fixed exporting a style pack over an existing file, style pack materials missing the Poiyomi and lilToon clean-up a normal save does, the drafts list not refreshing, a false "transparent" note on lilToon Multi materials, and saving into an Avistry folder Unity had not imported yet.
- Fixed mirror and symmetry missing pieces whose UVs cross the texture edge. The normal view now explains a custom or both-axes mirror.
- Fixed hiding every item in a menu folder leaving an empty folder behind when the menu was already an Avistry copy, Bring back after a folder was hidden, hidden switches missing from the normal view, Use originals leaving the hidden flag, and Remove deleting a value that a Modular Avatar item uses.
- Fixed Report a problem from windows other than Textures, and each Performance texture row being two links.
- Fixed Keyboard shortcuts… in the gear menu jumping back to Textures.
- Fixed Reset skill progress replacing the saved progress that Bring back restores when it is pressed twice.
- Fixed the History list emptying after Unity reloads scripts: the steps now come back with your layers.
- Fixed the AI helper's layer list for face-masked layers, moving a layer across a group, and its access level lasting beyond the Unity session.

### Compatibility

- Avistry runs in the Unity 2022.3 Editor. The avatar features need the VRChat SDK. Modular Avatar, Poiyomi, lilToon, VRCFury and Avatar Optimizer are optional.
- This pre-release is on the Dev channel. VCC shows it only with "Show pre-release packages" on, and stable users stay on 0.3.0 until the next stable version.
- Existing saved edits and drafts still open. Avistry's own copies of menu, value list and animator files are made next to your originals, which are never changed.

## [0.3.0] - 2026-11-25

### Highlights

- **Shade a curved surface.** Draw a gradient across the model, then drag its ends or edit its colour and opacity stops in the Scene view.
- **Paint exactly the faces you pick.** Select an earcup, a row of faces or the faces along a rim. Start a brush layer or gradient inside that selection.
- **Give a brush its own texture.** Search for fur, scratches, stitches, rivets or drips. Stabilise a mouse stroke, or tune how a pen responds to pressure and tilt.
- **Hand someone an editable look.** Save unfinished work as a named draft. Use Pack and Share to send layers and added artwork that another creator can preview on their own avatar.

### Feature drops

**Scene tools and gradients**

- Switch between Select, Recolour and Paint beside the model. Isolate edited parts to reach behind clothing. On a shared renderer, isolation can hide a clothing slot with its own submesh in the shaded Built-in Scene view.
- Place linear, circular or elliptical gradients across UV seams. Move the whole gradient, rotate it about its centre or extend it past the silhouette. When overlapping UVs would give a pixel two different colours, Avistry explains the conflict.

**Selection, brushes and Fill**

- Box and Lasso preview while you drag. Wand, Part and Tile show their result before you click. Select a face or boundary loop in either view. Advanced adds Face Loop, Vertex and Edge. The model and texture each have a UV wireframe switch.
- Select, Paint and Recolour use compact icon palettes beside the model. The editor pairs the same icons with short names for brush, fill, gradient, blend and recolour tools.
- Switch from Paint to picking and back with the current brush and layer. Recolour can highlight its own pieces while keeping your paint selection, including individual faces.
- Hovered and selected pieces have smooth outlines in the Scene view. A softer rim shows where a piece continues behind clothing, and the selection stripes are gone.
- Return to a recently edited part or texture to pick up its face and UV-piece selection where you left it. Clearing a selection is remembered too.
- Connected Fill can close small gaps in outlines. Fill matching colours on the clicked piece, the selection or the whole texture. Limit new marks to a band or box, or mirror brush, eraser and mask strokes on both axes or a custom plane.
- Set up a pen in either painting view. Try light and firm pressure on the test pad, see how the brush responds and save the range in a preset. Choose a fixed tip angle, follow the stroke or use tilt or rotation when the pen reports it.
- Switch Bristle between Dry, Natural and Loaded to change how much paint the strands lay down. The same control works when brushing a mask.
- Pick a brush shape by clicking its thumbnail or name. Use the arrow keys to browse the grid. The picker now recovers after Unity reloads scripts while the brush library is open.
- Paint colour, size and strength sit together above the brush library. Click a section title, chevron or count to open its controls in the editor or Scene view. Focused headings also respond to the left and right arrow keys.

**Layers and templates**

- Preview a template on the current edit and selection before applying it. Group neighbouring layers, merge compatible Paint layers while keeping strokes editable, or preview a rendered merge that you can separate later.
- Stack up to four additional RGB blend modes on a layer and set their order and strength. Copy a layer’s appearance while preserving the destination’s paint, placement and mask.

**Colour and materials**

- Colour Match can pair by brightness, closest colour or most-used colours. Advanced Copy lets you compare settings before creating a material copy for a compatible slot.
- Start painting from a white texture on a textureless Unity Standard or Standard Specular material. Quick material exposes tint and glow on both. On Poiyomi, review animated settings and clear an individual mark on an unlocked copy.

**Drafts and sharing**

- Search drafts by name, source texture or project folder. Drop a saved edit onto the canvas to reopen it.
- Review edits in a style pack together, see missing artwork or incompatible UVs, then open a draft or apply the checked parts. The recipient supplies the original textures, materials and meshes. One Undo restores the previous material assignments after a batch apply.

**Learning in Unity and on the website**

- Open **Tools → Avistry → Skill tree** to resume a lesson or explore a chapter. Open **Glossary** from the same menu to look up a term while you work.
- Follow 24 new lessons on painting and selection, editable layers and materials, and preparing an avatar for VRChat. Practise pen pressure, trace a toggle from the Expressions Menu to the FX controller, or work through Build & Test before uploading.
- The Learn page, skill tree and glossary cover the same 65 entries in English, Japanese, Korean and Simplified Chinese. Existing learning progress carries forward.

### Editor and performance

- Open Settings from the toolbar, including in narrow windows. Open the Avistry website there or choose **Reload Avistry** to refresh the tools and texture preview while keeping your layers.
- Choose **Review support report…** in Settings to see and copy editor and graphics details for Discord or GitHub. Avistry also offers a report after a detected Avistry error or an interrupted editor session.
- Picking a texture prepares its UV clipping while the preview opens, including at 4K. Avistry prepares the active brush during idle time and backs off when editor frames slow down. Long strokes reuse earlier marks, and unchanged layer masks and clipping reuse their prepared data.
- Normal maps, face shadows and mask textures process pixels in the background. Ambient occlusion spreads its GPU work across editor updates. You can cancel a bake, and changing the target discards an outdated result.
- Previewing a rendered layer merge keeps the result on the GPU until you choose **Keep merged layer**. Saving a texture moves seam padding and PNG encoding to a worker so the editor can respond during export.
- The first brush press on a selected UV piece builds its full-resolution mask faster, including the padding around seams.
- The Scene brush finds the surface under the pointer faster on clothed avatars. The UV canvas skips unused wireframes and empty selection overlays.
- Spray, bristles and drips share direction and variation across each dab. On supported graphics hardware, the Scene brush now fills the padding along UV seams in one pass, even on a 4K texture.
- Japanese, Korean and Simplified Chinese have clearer labels for selection, brushes, material settings and saving.
- Website: Follow a leather headset through selection, painting, layers, Colour Match and baking in the Features tour. The recordings show the Scene tools beside the model and the matching editor controls in English, Japanese, Korean and Simplified Chinese. Watch a mesh selection return on both the model and its UV map.

### Fixes

- Scene picks and strokes follow posed and unevenly scaled parts. Round brushes cross eligible UV seams with Smooth across joins, and covered surfaces break the stroke. Switching Unity stages cancels an unfinished drag.
- Interrupted gradients clear their temporary preview. Removing an inverted piece limit restores the whole layer. A missing Scene wireframe rebuilds when needed.
- Applying a normal map enables it on Unity Standard materials. If you re-enable a map that was already assigned, Unity may keep it enabled after Undo. Avistry explains this when you re-enable it.
- Textures with the same name keep separate baked files. PNG-only and cancelled saves preserve the material assignment.
- History restores this edit’s layers independently of other Unity work. Earlier saved edits can be found again after their files move or are renamed in Unity.

### Compatibility

- Avistry runs in the Unity 2022.3 Editor. A pen is optional. Pen tilt and rotation depend on the information Unity receives from the device.
- Existing saved edits still open from their original folders. New drafts go in `Assets/Avistry/Drafts` and generated edits and material copies in `Assets/Avistry/Output`. Style packs with ordinary brush layers can open without optional pen-direction samples.

## [0.2.0] - 2026-11-22

First public release of Avistry.

### Highlights
- Recolour a part of your avatar through the shader's own colour settings (Poiyomi and lilToon), or paint a new
  texture on layers, and save the result as a new PNG. Your original files are never changed.
- Pick parts and pieces on the texture or right on the model, with Box, Lasso, Wand, Part and Tile tools.
- A painting app inside Unity: brushes, fill, gradients, blur and smudge, mirror painting, and 28 blend modes.
- Layers with masks, clipping and correction layers (hue, levels, tone curve and more), plus image layers for
  stickers and logos.
- Colour Match makes one material take the colours of another, for example hair matched to an outfit.
- Bake ambient occlusion, a normal map and a face shadow map, and put them on the material in one click.
- A built-in Glossary with info cards and a skill tree for people new to Unity.
- An optional AI helper that works through the free MCP for Unity package. It starts Off, and every change can be
  undone.

### Added

**Target and parts**
- Open it from **Tools › Avistry › Textures**. Tabs: 1 · Pick, 2 · Recolour, 3 · Limit, 4 · Paint, 5 · Save. A mesh
  is called a *part* and a UV island a *piece*.
- **Edit several parts at once** (*Parts on this texture*): parts whose own material uses the same texture (hair
  pieces with separate materials, for example) can be ticked. Their pieces join the texture view, the preview shows on
  them, and one save gives each of their materials the new texture. Ticking is undoable.
- *Choose a part from a list…* and *Pick another part* when a material slot is empty or a part has no UVs; *Fix N
  image settings* fixes every import setting problem at once.
- **Check this avatar's materials**: finds broken shaders, missing textures, placeholder materials and wrong
  texture settings, with safe one-click fixes.
- The tool finds your part again, with the same material, texture and selection, after Unity restarts or a scene is
  reopened.
- **Change the earlier edit instead**: open a texture Avistry made and it offers the layers that made it, so you can
  change them instead of painting on top.
- **Compare: Original** in the toolbar shows the untouched texture, on the texture view and on the avatar. The **View**
  menu turns the UV wireframe, the selected pieces, the transparency checkerboard, the live preview on the avatar and
  the Scene view highlight on or off, and *Resolution while editing* sets how big the working copy is.

**Recolour**
- Recolour materials through the shader's own colour settings (Poiyomi Pro and lilToon), with an Unlock line for
  locked Poiyomi materials.
- Shift hue, saturation and brightness, or move one colour of the texture to a new one (*Or shift the selected colour
  to*). Shadow, rim light, matcap and outline colours can follow; glow (Emission) only when you switch it on.
  **Also recolour other materials** takes along the materials that share the texture, with *Same texture*, *All* and
  *Only this*.
- **Quick material**: change tint, glow, rim light, matcap, shadow colour, outline, metal and glitter for Poiyomi and
  lilToon materials. It only edits a copy Avistry made. **Make an editable copy** makes one and puts it on the part,
  and Ctrl+Z puts the original back.
- **Recolour by part** (*One piece at a time*): colour one part of the model, then the next, and every part keeps its own colour. Pick parts
  on the model in the Scene view or on the texture view. Each part becomes a *Recolour part* layer that is saved into
  the PNG.
- **White and grey parts take a colour**: *Shift colours | Tint* per part, and *Tint the material (Main Color)* for a
  grey main texture. The Hue / Saturation / Lightness layer has *Adjust | Add colour | Set colour* (OKLCh) so greys
  can take a colour too.
- *Colour changes on this texture*: a summary of every kind of change that is on, each with Reset, Remove or Show.
- **Colour Match layer**: takes another material's colours (hair matched to the outfit, say) while keeping shading and
  detail. Finds and pairs the main colours of both textures, with editable pairs, softness, brightness and colour
  amount. It can match to a material or to any texture, and *Keep whites and blacks* keeps highlights and shadows crisp.
- **Match on the model**: click a spot on your part and a spot on the part to match; the tool compares their
  rendered colours and adjusts until they look the same, in one undo step.
- **Also match material settings**: copies shadow, lighting, optional rim, shine, outline and glow (Emission) settings
  from the matched material when both use the same shader. It shows the list first and is undoable.
- Colour swatches and the Scene picker use the colour a material gives its texture (lilToon Main Color, HSV / Gamma,
  gradation map, adjust mask, 2nd and 3rd layers, and Poiyomi's colour adjust), so picks match what you see.

**Select**
- **Selection tools**: Box, Lasso, Wand (pick by colour), Part and Tile, in the texture view and on the model in the
  Scene view. Shift adds and Ctrl removes. **Grow** and **Shrink** add or remove the pieces that touch the selection.
  On the model, Box and Lasso skip pieces that other parts cover, and a click selects the piece you can see.
- **Wand layer mask**: the Wand can also mask the current layer to one colour area, pixel by pixel.
- **Scene bar**: a small bar at the bottom left of the Scene view with the selection tools, Everything, Nothing,
  Invert, Spotlight, and brush size and strength while painting.
- **UV tiles**: when a part's UVs go beyond the texture square, a tile grid shows the tiles and selects one with a
  click, and 3 · Limit lists them.

**Paint**
- Brushes (presets; round, square, bristle and spray tips; airbrush build-up; grain, jitter, pen pressure), and
  **Save this brush** to keep your own under *More brushes*. Eraser, Fill (whole piece or similar colour, tolerance, area
  scaling) and Gradient (linear, circle, ellipse, edge process, gradient sets, dithering).
- **Blend tool**: Blur and Smudge, kept inside each piece so seams stay clean, on a Paint layer so it can be erased or
  undone.
- **Colour mixing brush** (amount of paint, colour stretch), a **picker circle**, and **colour jitter** (hue,
  saturation, luminosity, blend with sub colour).
- **Only recolour existing paint**: new strokes only change what is already on the layer.
- **Main and sub colour** with X to swap, and a "Main colour → sub colour" gradient option.
- **Colour palettes** (History, Colour set, Approximate colour, Intermediate colour) and **Eyedropper settings**
  (Reference: image, original texture, current layer or top layer; average colour; add picks to a set). Pick colours
  from the texture, the model or anything in the Scene view.
- **Symmetry painting**: strokes are mirrored through the 3D model, with automatic mirror-plane detection, a line-up
  score and the plane drawn in the Scene view. It only mirrors where the other side really matches.
- **3D brush** (Paint across seams): strokes painted on the model are spheres on its surface, so they cross seams and
  are not distorted by the UV layout. Works with round tips, Symmetry, blur, colour mixing and mask painting, on one-sided
  and two-sided parts; other tips, scatter and Smudge paint on the texture as usual.
- **Mask builder**: creates and assigns empty shader masks (emission, rim, matcap…) ready to paint, with per-layer
  R / G / B / A channel switches.

**Layers**
- Paint layers and adjustment layers: hue / saturation / lightness, levels, gradient map, solid colour, brightness /
  contrast, colour balance, tone curve, posterise, invert, threshold, ombré and drawn gradients, with 28 blend modes
  (CLIP STUDIO PAINT names), opacity and ready-made looks.
- **Layer masks** for every layer type: paint with Reveal / Hide / Fill, start from "show everything" or "hide
  everything", invert or delete. Hidden areas are shown in red while you edit.
- **Clip to layer below** for every layer type; clipped layers are marked ↳.
- **Limit to pieces**: a layer can show on the whole texture or only on selected pieces.
- **Image layer** for stickers and logos, with handles on the texture view: drag the corners to scale (Shift keeps the
  shape), the circle to rotate (Shift snaps to 15°), the centre dot to move.
- **Flatten decals** (Poiyomi Decal 1–4, lilToon 2nd / 3rd texture) with exact placement; the decal is switched off on
  the saved material.
- **My looks**: *Save these layers as my look…* keeps the whole layer stack, and it appears with the ready-made looks
  (*Show my looks folder* opens where they are kept).
- **Copy / paste layer settings**: right-click a layer for *Copy settings* and *Paste settings*, also across parts and
  sessions. One undo step.
- **History list** under the layer list: the steps of this edit, newest first. Click a step to go back to it.
- "Where the paint goes" explains why an edit might not show (clipped layers, hidden base layers, strong Emission).

**Maps**
- **Ambient occlusion bake** (*Make maps*): soft shading in creases and where parts are close, baked on the GPU from
  the model in its current pose, with no seams across pieces. Saved as `<texture>_AO.png` and added as a Multiply layer
  you can fade or mask.
- **Normal map from the texture**: bumps from the light and dark details, with Strength, Smoothness and *Dark parts
  stick out*. Saved as `<texture>_normal.png`. *Combine with …* keeps the material's existing normal map, and *Use it*
  puts it in the normal map slot (Poiyomi and lilToon), undoable.
- **Face shadow map**: a toon face shadow ("SDF") map made from the face part, for lilToon and Poiyomi. Saved as
  `<texture>_FaceShadow.png`; *Use it* assigns it and switches the shading to SDF (undoable), and *Swap left and
  right* fixes a flipped shadow.

**Save**
- Bakes a new PNG and a copy of the material; the original files are never changed. *Save edit for later* keeps the
  layers so you can reopen and change them (edits saved by earlier test builds still open).
- Three save choices: *New PNG + new material copy*, *New PNG, update the existing material* and *New PNG only*
  (Simple mode shows the first). The Save tab and the confirm dialog say which other parts change too. Names never chain (`White_ats_2`, not `White_ats_ats`).
- *Dither* (Advanced) keeps smooth gradients from showing steps in the saved PNG.
- **Seam padding on save**: the empty space around pieces is filled with their edge colours, so mip maps don't pull the
  background into seams.
- Save state at a glance: a dot or tick on the Save tab, a "Not saved yet" pill, and a Saved block with Show file.
- **Copy diagnostics** (Help menu, and the dialog when saving fails): a short report of Unity, graphics and texture
  details, shown before anything is copied, with file paths and user names removed.

**Learning and help**
- **Simple and Advanced mode** (toolbar button, panel header, or Help › Advanced mode). Simple shows the everyday
  controls; Advanced shows every setting. The choice is remembered.
- **Info icons and a Glossary** (Help › Glossary…): click an ⓘ for a plain-language card with What it is, When to use
  it, an example, a **Try it** box with **Show me** (opens the right tab and outlines the control), and a **Watch out**
  line.
- **Skill tree** in the Glossary: 40 skills in 6 tiers, from the Unity windows to baked maps. A skill is marked Done
  when you do the thing in the tool, or with **I've got it**. Nothing is ever locked. Tier medals and an "Avistry
  graduate" medal, with toasts you can turn off. Progress stays on this computer, and **Reset skill progress** clears it.
- **Learn more online**: every Glossary card links to the same word in the online glossary and, where there is one,
  to the part of the feature tour that shows it (most with a short video). The skill tree links to the same skill on
  the website, and Help › Online guide opens the tour for the tab you are on. Each link shows its address and opens in
  your browser only when you click it; nothing is loaded before that.
- A short "New to Unity?" note at the top of the panel, with *Start the skill tree*, *Glossary…* and *Hide this for
  good*. The Glossary's menu has *I know Unity already*, A–Z order, *Show toasts*, *Show dots on new info icons* and
  *Bring back my skill progress*.
- **Help › Keyboard shortcuts…** lists the keys (S, B / E, G, J, I, X, [ ], F and more).
- **Update check (optional)**: asks to check GitHub once a day for a new version (or any time with **Tools › Avistry ›
  Check for Updates**). It is off until you turn it on, only
  asks GitHub's public "latest release" page for the version number and sends nothing about you or your project. A
  small bar shows What's new, How to update and Skip this version.
- Messages offer a one-click fix where one is safe (Undo, Paint anywhere, Set to 100%, Affect everything, Switch it on,
  Turn all on, Try again, Use a copy instead).
- Tools › Avistry › Validate glossary checks the Glossary text.
- **Japanese, Korean and Simplified Chinese** (Help › Language): the window, the Glossary and the skill tree follow
  Unity's editor language, or the language you choose. The translations started from DeepL and were checked for meaning and
  terms (the Glossary and skill tree line by line); text without a translation stays in English.

**AI helper (optional)**
- With the separate free MCP for Unity package, an AI app can pick parts, select pieces, recolour and add layers.
  Help › Connect an AI helper… explains the steps. It starts Off, with Look only and Look and edit levels and a Stop
  button. Each change is one Ctrl+Z step named "AI: …". Saving, making maps or seeing a picture of your texture waits
  for your Allow (or *Allow saves / pictures until Unity closes*), and *Recent helper actions* lists what it did. See the README section "Use it with an AI helper".

**Side panel**
- A narrow side panel (260 px wide), with Painting options and Layer settings starting closed, brush buttons with a
  small stroke preview, and the panel shown beside the canvas in windows 540 px or wider.

### Changed
- Opening a part starts on its main colour texture instead of a mask or normal map.

### Fixed
- Baking ambient occlusion no longer saves an all-white map when a Scene view camera is active.
- Painting on the model with "Smooth across joins" no longer draws nothing while the Scene view's camera is active.
- Clicking the model selects the piece you can see, not one hidden under clothing, and parts whose renderer is
  switched off can no longer be picked.
- The side panel no longer clips at its narrowest width, and the Paint panel no longer runs wider than the window.
- The AI helper window is translated too, and brush buttons and the Scene bar's Spotlight button no longer cut off
  Japanese, Korean and Chinese names.
- About 300 Japanese, Korean and Chinese labels that were translated in the wrong sense are corrected (for example
  Fill, Outline, Original, Matcap, Ellipse and Tip), and tab names inside messages match the real tabs. Labels that
  were cut off in Colour Match, Save and Quick material are shorter.
- Empty layers left by undo or a script reload are dropped (with one Console warning) instead of breaking the layer
  list and the save.
- Unlocking Poiyomi 9.1 materials works again.
- The window no longer throws errors when the texture being edited is deleted or replaced while it is open.
- The Save tab no longer says "No edits yet" right after a save, and the layers are only called "not saved yet" when
  they really are unsaved.
- Changing "Only recolour existing paint" now counts as an edit, and the "Switch effect on" button acts on the right
  material.

[Unreleased]: https://github.com/avistry/avistry/compare/v0.4.0-beta.3...HEAD
[0.4.0-beta.3]: https://github.com/avistry/avistry/compare/v0.4.0-beta.2...v0.4.0-beta.3
[0.4.0-beta.2]: https://github.com/avistry/avistry/compare/v0.4.0-beta.1...v0.4.0-beta.2
[0.4.0-beta.1]: https://github.com/avistry/avistry/compare/v0.3.0...v0.4.0-beta.1
[0.3.0]: https://github.com/avistry/avistry/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/avistry/avistry/releases/tag/v0.2.0
