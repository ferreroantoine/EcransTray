# EcransTray

Petite application Windows qui vit dans la barre des tâches et gère tes écrans : luminosité, HDR, fréquence, réveil des écrans qui ne se rallument pas, et une veille « sécurisée » qu'un mouvement de souris involontaire ne réveille pas.

Inspirée de [Twinkle Tray](https://github.com/xanderfrangos/twinkle-tray), avec en plus tout ce qui manquait pour un setup multi-écrans capricieux.

## Fonctionnalités

**Panneau (clic gauche sur l'icône)**
- Une carte par écran : luminosité (DDC/CI), HDR on/off, fréquence de rafraîchissement (menu déroulant), extinction de cet écran seul.
- **Réveiller** : rallume les écrans, remet le mode Étendre et redémarre le pilote graphique si un écran manque encore.
- **Veille sécurisée** : éteint les écrans et bloque souris et clavier. Il faut 5 appuis clavier en moins de 4 s pour réveiller (configurable). Ctrl+Alt+Suppr reste toujours disponible.

**En arrière-plan**
- Réveil automatique quand un écran n'est plus détecté après une veille ou un déverrouillage.
- Alerte quand un écran revient avec moins de Hz que d'habitude (lien HDMI/DisplayPort mal négocié).
- Luminosité programmée selon l'heure.
- HDR automatique quand un jeu de la liste est lancé.
- Luminosité liée entre les écrans.
- Raccourcis clavier globaux (veille sécurisée, réveil, luminosité ±10 %, HDR).

**Paramètres** : fenêtre dédiée (Général, Luminosité, HDR et jeux, Veille sécurisée, Raccourcis, Avancé).

## Installation

Télécharge **`EcransTray-Setup.exe`** depuis les [Releases](../../releases) et lance-le. Pas besoin de droits administrateur ni de runtime à ajouter (.NET Framework 4.8 est fourni avec Windows 10/11).

L'installateur :
- installe dans `%LOCALAPPDATA%\Programs\EcransTray`, ou dans un autre dossier si tu le choisis ;
- ajoute un raccourci au menu Démarrer, et sur le bureau si tu le demandes ;
- lance EcransTray au démarrage de Windows (option cochée par défaut) ;
- inscrit l'appli dans Paramètres → Applications → Applications installées, pour la désinstaller proprement ;
- met à jour une installation existante en gardant tes réglages.

Installation silencieuse : `EcransTray-Setup.exe /S`. Désinstallation silencieuse : `uninstall.exe /uninstall /S`.

Version portable : `EcransTray.exe` seul fonctionne aussi, sans installation.

## Compiler

Aucun SDK nécessaire, le compilateur C# fourni avec Windows suffit :

```powershell
./build.ps1
```

Produit `EcransTray.exe` et l'installateur `EcransTray-Setup.exe` (qui embarque l'appli). Le numéro de version est dans `src/AssemblyInfo.cs` ; l'icône `assets/EcransTray.ico` se régénère avec `installer/make-icon.ps1`.

## Fichiers

- Réglages : `%APPDATA%\EcransTray\settings.ini` (rechargés à chaud quand le fichier change)
- Journal : `%APPDATA%\EcransTray\log.txt`

## Limites connues

- La luminosité et l'extinction d'un seul écran passent par DDC/CI : l'option doit être activée dans le menu de l'écran.
- Le mode HDR interne de l'écran (menu OSD) ne peut pas être piloté : règle-le sur « Auto » pour qu'il suive Windows.
- Certains écrans mis en veille par DDC/CI se « débranchent » pour Windows ; utilise alors « Réveiller ».

## Licence

[MIT](LICENSE)
