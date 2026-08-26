# Mouse Remapper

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
| **Assigner…** | ouvre une boîte : choisis un bouton de souris dans la liste, appuie sur une touche du clavier, ou clique dans la zone grise avec le bouton voulu |
| **✕** | remet le bouton à son comportement d'origine |
| **Bloquer le bouton** | le bouton ne fait plus rien du tout |
| **Remap actif** | coupe / rallume tous les remaps d'un coup |

### Envoyer un clic molette depuis M4 ou M5

C'est le cas le plus demandé, et il a sa propre voie : **Assigner… → liste « Envoyer un
bouton de souris » → M3 (clic molette) → Choisir → Valider**. La liste existe précisément
parce que compter sur un vrai clic molette supposerait que la souris en ait un, et qu'il ne
soit pas lui-même remappé.

Un bouton ne peut pas s'envoyer lui-même : le déclencheur est retiré de la liste, et un
profil qui contiendrait une telle assignation est remis en passthrough au chargement.

### Un bouton ne réagit pas ? Le panneau Diagnostic

**Diagnostic…** ouvre un moniteur qui affiche en direct chaque événement d'entrée qui parvient
à Windows. Appuie sur tes boutons un par un : ce qui arrive s'affiche, et **ce qui n'arrive
pas ne s'affiche pas** — c'est précisément l'information utile.

Si un bouton ne produit aucune ligne alors que tu appuies dessus, il n'atteint jamais Windows.
Le pilote de la souris l'a intercepté avant, et **aucun logiciel de remappage ne peut le
récupérer** : il faut le remettre sur « bouton souris » dans le logiciel du fabricant (Razer
Synapse, Logitech G HUB, SteelSeries GG…).

Une case optionnelle permet de surveiller aussi le clavier, pour le cas fréquent où le pilote
convertit un bouton pouce en frappe clavier. Le clavier n'est écouté que pendant que cette
fenêtre est ouverte et cette case cochée, et rien n'est écrit sur disque.

### Raccourcis globaux

| Raccourci | Effet |
|---|---|
| `Ctrl + Alt + Shift + P` | coupe ou rallume le remap depuis n'importe quelle application |
| `Ctrl + Alt + Shift + Q` | **quitte l'application**, même fenêtre cachée et icône disparue |

Le premier sert si tu as remappé M1 et que tu ne peux plus rien cliquer. Le second est le
filet de sécurité : quoi qu'il arrive à la fenêtre ou à l'icône, l'appli reste fermable.

### Fermer l'application

Par défaut, la croix réduit dans la zone de notification (à côté de l'horloge) et l'appli
continue de tourner — c'est ce qu'on veut d'un remappeur. Trois façons d'en sortir :

- le bouton **Quitter** de la fenêtre ;
- clic droit sur l'icône de notification → **Quitter** ;
- `Ctrl + Alt + Shift + Q` de n'importe où.

Décoche **« Fermer la fenêtre réduit dans la zone de notification »** si tu préfères que la
croix quitte directement. Un « Fin de tâche » du gestionnaire des tâches et un arrêt de
Windows sont toujours honorés, quel que soit ce réglage.

Le profil est sauvegardé automatiquement dans `%AppData%\MouseRemapper\profile.json`,
par écriture atomique : une coupure au mauvais moment ne peut pas laisser un fichier tronqué.

---

## Comment ça marche

Le programme installe un **hook souris bas niveau** (`SetWindowsHookEx` / `WH_MOUSE_LL`).
Windows lui présente chaque événement souris *avant* de le livrer à l'application active ;
le hook peut alors le laisser passer ou l'avaler en retournant `1`. Quand un bouton est
remappé, on avale l'événement d'origine et on injecte l'entrée de remplacement avec
`SendInput`.

Quelques détails font toute la différence entre « ça marche » et « ça marche vraiment » :

- **Le callback du hook ne bloque jamais.** C'est le point le plus important de tout le
  projet. Un hook `WH_MOUSE_LL` est appelé sur le thread qui l'a installé, et Windows lui
  accorde un budget de quelques centaines de millisecondes (`LowLevelHooksTimeout`) avant de
  le **désactiver silencieusement**. Appeler `SendInput` depuis le callback y rentre en plus
  de façon réentrante. Le callback se contente donc de décider, puis dépose un lot d'`INPUT`
  dans une file ; un thread dédié fait l'appel bloquant. Mesuré : ~0,1 ms par événement.
- **Un chien de garde surveille le hook.** Si Windows le désactive quand même, rien ne le
  signale : l'appli tourne, le statut reste au vert, et plus rien ne marche. Toutes les trois
  secondes on compare « le curseur a bougé » et « on a reçu un événement ». Si le premier est
  vrai et le second faux, le hook est mort et on le réinstalle.
- **Les touches sont envoyées en scancode**, pas en virtual-key. Beaucoup de jeux lisent le
  clavier via DirectInput / Raw Input et ignorent purement et simplement les entrées
  virtual-key. Le scancode, lui, passe partout.
- **Appui et relâchement sont distincts.** M4 → `Espace` ne « tape » pas Espace : il envoie
  `keydown` sur l'appui et `keyup` sur le relâchement. Maintenir M4 maintient la touche.
- **Ce qui est enfoncé est toujours relâché.** L'action est figée à l'appui : couper le remap
  ou changer d'assignation pendant qu'un bouton est tenu relâche bien ce qui a été envoyé, et
  pas autre chose. Sans ça on laisse une touche coincée en position enfoncée.
- **On ne s'enferme pas dehors.** Les clics qui atterrissent sur les fenêtres du programme
  lui-même ne sont jamais avalés, le raccourci global reste toujours disponible, et l'icône
  de notification est recréée si l'explorateur redémarre.

### Structure

```
src/
  Program.cs              point d'entrée, instance unique, garde-fous d'exception
  Native/Win32.cs         toutes les déclarations P/Invoke, et elles seules
  Core/Remap.cs           le modèle : un bouton → une action
  Core/Profile.cs         chargement / sauvegarde atomique du JSON
  Core/RemapEngine.cs     le hook, la décision d'avaler, le chien de garde
  Core/InputSender.cs     construction des structures INPUT (sans effet de bord)
  Core/InputInjector.cs   la file et le thread qui appellent SendInput
  Core/InputTrace.cs      une ligne du panneau Diagnostic
  Core/KeyboardWatcher.cs hook clavier, ouvert uniquement pendant le Diagnostic
  UI/MainForm.cs          la fenêtre principale + icône de notification
  UI/CaptureDialog.cs     la boîte "appuie sur une touche"
  UI/DiagnosticForm.cs    le moniteur d'entrées en direct

tests/MouseRemapper.Tests/
  RemapEngineTests.cs     la logique de décision, sans installer de vrai hook
  ProfileTests.cs         persistance et remise d'aplomb des profils douteux
```

### Tests

```bash
dotnet test tests/MouseRemapper.Tests/MouseRemapper.Tests.csproj
```

Les tests appellent la décision du hook avec la structure que Windows lui passerait, et
remplacent l'injection par une capture — la suite vérifie donc les vraies entrées produites
sans bombarder la machine de clics.

## Limites connues

- **Applications lancées en administrateur.** Un processus non élevé ne peut pas hooker un
  processus élevé : le remap sera sans effet dans une fenêtre admin. Lance Mouse Remapper en
  administrateur pour couvrir ces cas.
- **Jeux compétitifs avec anti-cheat.** Certains anti-cheats considèrent tout hook d'entrée
  comme suspect. C'est un outil d'accessibilité et de confort, pas un outil de triche
  (aucune automatisation, aucune macro, un appui = un appui) — mais vérifie le règlement du
  jeu avant de l'utiliser en ligne.
- **Boutons confisqués par le pilote de la souris.** C'est la limite la plus fréquente, et
  elle n'a rien à voir avec ce programme. Sur beaucoup de souris gaming, le logiciel du
  fabricant peut réassigner les boutons pouce en macro ou en frappe clavier : le bouton
  n'émet alors plus aucun événement souris, et rien ne peut l'intercepter — pas plus ce
  programme qu'un autre. Le panneau **Diagnostic** le montre en une seconde : si le bouton
  n'y produit aucune ligne, va le remettre sur « bouton souris » dans le logiciel du
  fabricant.
- **Boutons au-delà de M5.** Windows ne connaît que cinq boutons de souris standard. Les
  boutons supplémentaires des souris gaming passent par le pilote du constructeur et ne sont
  pas visibles ici.
- **La rotation de la molette n'est pas remappable** pour l'instant. Le *clic* molette
  (M3), lui, se remappe dans les deux sens comme n'importe quel autre bouton.

## Compiler soi-même

Il faut le [SDK .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
dotnet run
```

Pour produire le `.exe` autonome :

```bash
dotnet publish MouseRemapper.csproj -c Release -o publish
```

Le fichier se trouve dans `publish/MouseRemapper.exe`.

## Licence

[MIT](LICENSE)
