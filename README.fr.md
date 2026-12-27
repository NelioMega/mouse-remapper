# Mouse Remapper

[English version](README.md)

Réassigne les boutons de ta souris (**M1 → M5**) sur des touches du clavier, sur d'autres
boutons de souris, ou sur rien du tout. Windows 10 / 11, un seul `.exe`, rien à installer.

> Ta souris a des boutons pouce que la moitié des logiciels ignorent ? Mets `Espace` sur M4
> et `Ctrl + Z` sur M5, et ça marche partout.

---

## Installation

1. Télécharge `MouseRemapper.exe` depuis la page [Releases](../../releases).
2. Double-clic. C'est tout — pas d'installeur, pas de runtime à installer.

Windows SmartScreen affichera probablement « Windows a protégé votre ordinateur » au premier
lancement : c'est normal pour un exécutable non signé (une signature de code coûte quelques
centaines d'euros par an). Clique sur **Informations complémentaires → Exécuter quand même**.

## Utilisation

| | |
|---|---|
| **Assigner…** | ouvre une boîte : appuie sur la touche voulue, ou clique dans la zone grise avec un bouton de souris |
| **✕** | remet le bouton à son comportement d'origine |
| **Bloquer le bouton** | le bouton ne fait plus rien du tout |
| **Remap actif** | coupe / rallume tous les remaps d'un coup |

**Raccourci de secours : `Ctrl + Alt + Shift + P`** coupe ou rallume le remap depuis
n'importe quelle application. Utile si tu as remappé M1 et que tu ne peux plus rien cliquer.

Fermer la fenêtre réduit l'app dans la zone de notification (à côté de l'horloge) ; elle
continue de tourner. Clic droit sur l'icône → **Quitter** pour l'arrêter vraiment.

Le profil est sauvegardé automatiquement dans `%AppData%\MouseRemapper\profile.json`.

---

## Comment ça marche

Le programme installe un **hook souris bas niveau** (`SetWindowsHookEx` / `WH_MOUSE_LL`).
Windows lui présente chaque événement souris *avant* de le livrer à l'application active ;
le hook peut alors le laisser passer ou l'avaler en retournant `1`. Quand un bouton est
remappé, on avale l'événement d'origine et on injecte l'entrée de remplacement avec
`SendInput`.

Trois détails font toute la différence entre « ça marche » et « ça marche vraiment » :

- **Les touches sont envoyées en scancode**, pas en virtual-key. Beaucoup de jeux lisent le
  clavier via DirectInput / Raw Input et ignorent purement et simplement les entrées
  virtual-key. Le scancode, lui, passe partout.
- **Appui et relâchement sont distincts.** M4 → `Espace` ne « tape » pas Espace : il envoie
  `keydown` sur l'appui et `keyup` sur le relâchement. Maintenir M4 maintient la touche.
- **On ne s'enferme pas dehors.** Les clics qui atterrissent sur les fenêtres du programme
  lui-même ne sont jamais avalés, et le raccourci global reste toujours disponible.

### Structure

```
src/
  Program.cs              point d'entrée, verrou d'instance unique
  Native/Win32.cs         toutes les déclarations P/Invoke, et elles seules
  Core/L.cs               les textes en français ou en anglais
  Core/Remap.cs           le modèle : un bouton → une action
  Core/Profile.cs         chargement / sauvegarde du JSON
  Core/RemapEngine.cs     le hook, la décision d'avaler, l'état des touches enfoncées
  Core/InputSender.cs     l'injection SendInput
  UI/MainForm.cs          la fenêtre principale + icône de notification
  UI/CaptureDialog.cs     la boîte "appuie sur une touche"
```

## Limites connues

- **Applications lancées en administrateur.** Un processus non élevé ne peut pas hooker un
  processus élevé : le remap sera sans effet dans une fenêtre admin. Lance Mouse Remapper en
  administrateur pour couvrir ces cas.
- **Jeux compétitifs avec anti-cheat.** Certains anti-cheats considèrent tout hook d'entrée
  comme suspect. C'est un outil d'accessibilité et de confort, pas un outil de triche
  (aucune automatisation, aucune macro, un appui = un appui) — mais vérifie le règlement du
  jeu avant de l'utiliser en ligne.
- **Boutons au-delà de M5.** Windows ne connaît que cinq boutons de souris standard. Les
  boutons supplémentaires des souris gaming passent par le pilote du constructeur et ne sont
  pas visibles ici.
- **La molette n'est pas remappable** pour l'instant.

## Compiler soi-même

Il faut le [SDK .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
dotnet run
```

Pour produire le `.exe` autonome :

```bash
dotnet publish -c Release -o publish
```

Le fichier se trouve dans `publish/MouseRemapper.exe`.

## Licence

[MIT](LICENSE)
