# Desktop App

Outil tout-en-un pour Windows 10/11 : organise le bureau en « casiers », et réunit dans une
même fenêtre l'entretien et la sécurité du PC (accélérateur, nettoyeur, pilotes, réseau,
signatures, audit de sécurité).

C'est une application originale. Elle s'inspire du principe des organiseurs de bureau et des
utilitaires d'entretien (boîtes d'icônes, nettoyage de caches, moniteur réseau…) mais ne
contient aucun code, nom, image ni réglage d'un produit existant.

L'interface est disponible en **6 langues** — français, anglais, espagnol, allemand, italien, portugais.

> 🇬🇧 English version: [README.md](README.md)

## ▶ Visite des fonctionnalités

Une visite guidée de 69 secondes, sans voix mais sous-titrée, de chaque onglet — du score
Santé du PC aux vérifications de sécurité défensive.

https://github.com/user-attachments/assets/1c05dc1d-da1f-484a-ab3e-d43d9c976992

*Vous préférez la télécharger ? Récupérez le MP4 depuis la [version v3.6](https://github.com/Pedro942/desktop-app/releases/tag/v3.6).*

## La fenêtre principale (onglets)

Un double-clic sur le raccourci « Desktop App » ouvre la fenêtre principale ; les casiers du
bureau, eux, restent toujours en place. Les onglets :

- **Vue d'ensemble** : un **score Santé du PC** (0–100 qui agrège sécurité, mises à jour, démarrage
  et exposition réseau, avec des actions en un clic), le processeur/mémoire/disque/réseau en direct,
  l'accès aux outils, et un bouton **Exporter un rapport** (bilan HTML autonome).
- **Accélérateur** : rend la mémoire retenue par les programmes, ferme les applications
  gourmandes (après confirmation), active/désactive les programmes lancés au démarrage, et
  mesure l'**impact réel au démarrage** (temps relevé par Windows au dernier boot et programmes
  qui l'ont le plus ralenti ; la lecture du journal de performances demande les droits admin).
- **Nettoyeur** : fichiers temporaires, caches des navigateurs et des applications, Corbeille.
  Analyse d'abord (rien n'est supprimé), puis nettoyage après confirmation. Vos documents ne
  sont jamais touchés ; les fichiers en cours d'utilisation sont conservés.
- **Stockage** : trois vues — **gros fichiers** d'un dossier, **doublons** (même contenu, SHA-256,
  une copie toujours conservée), et **programmes installés** (du plus lourd au plus léger, avec le
  désinstalleur de l'éditeur, puis **« Chercher les restes »** pour nettoyer les dossiers résiduels
  laissés après la désinstallation). Les suppressions vont à la Corbeille.
- **Pilotes** : pilotes installés, périphériques en défaut, et recherche des mises à jour
  proposées par Windows Update (rien n'est installé : le bouton mène à Windows Update).
- **Matériel** : l'inventaire de tout votre matériel — **santé des disques (SMART)**, **usure de la
  batterie**, et tous vos périphériques (souris, clavier, écrans, carte graphique, audio, manettes,
  réseau). La carte **Couleurs de l’écran en direct** synchronise les lumières compatibles avec
  l’image de l’écran choisi. Pour les DPI, les macros et les profils, utilisez le bouton « Logiciel ».
- **Réseau** : quelles applications utilisent Internet en temps réel, graphe du débit, alerte
  à la première connexion d'un programme, et blocage par le pare-feu Windows (accord admin).
- **Réseau local** : inventaire de votre réseau — appareils joignables (IP, adresse MAC,
  fabricant, nom NetBIOS/DNS, détection des MAC aléatoires des téléphones), services que chacun
  laisse ouverts (un Telnet/SMB/bureau à distance exposé est signalé), et sécurité des réseaux
  Wi-Fi. Chaque appareil se déplie pour une **analyse approfondie** (plus de 200 ports courants)
  qui identifie le service par sa bannière (serveur HTTP, nom du certificat TLS, bannière SSH/FTP).
  Découverte par ARP et connexion TCP ordinaire ; il regarde seulement **votre** réseau et
  n'attaque, ne casse ni n'usurpe rien. Un **historique** (7 jours) montre les données échangées par
  jour et les applications les plus actives. Un récapitulatif **Exposition réseau** regroupe les
  services à risque (Telnet, FTP, bureau à distance, partage, bases de données) et les interfaces
  souvent livrées avec des **identifiants par défaut** (box/routeur, caméra, imprimante) — signalés,
  jamais testés. Un **score de sécurité du réseau** (0–100, comme la Santé du PC) résume l'exposition.
- **Proxy & VPN** : faites passer **toute la connexion de ce PC par un proxy**. Collez votre clé API
  **WebShare** pour récupérer vos proxys, choisissez le serveur, et activez/désactivez d'un bouton.
  Le proxy est posé comme **proxy système Windows** (par-utilisateur, sans droits administrateur,
  réversible), avec un **relais local** qui ajoute l'authentification du proxy ; navigateurs et la
  grande majorité des applications passent alors par lui. Votre clé et les identifiants sont
  **chiffrés sur ce PC** (DPAPI) et ne quittent jamais votre machine ; le proxy se rétablit à
  l'ouverture de session et se coupe proprement quand vous quittez l'app. La page **détecte aussi
  les VPN installés** (Hotspot Shield, NordVPN, Proton…) et permet de les **lancer** d'ici ; le choix
  du serveur se fait ensuite dans la fenêtre du VPN. (Forcer 100 % des paquets, même des applications
  qui ignorent le proxy système, demanderait un pilote VPN/TUN, hors de ce module.)
- **Sécurité** : vérifie la signature numérique de tout ce qui tourne, se lance au démarrage
  ou utilise le réseau ; état de l'antivirus et du pare-feu. Lien VirusTotal par empreinte.
- **Audit** : état des lieux **en lecture seule** de la configuration de sécurité du PC
  (antivirus, pare-feu, UAC, bureau à distance, SMBv1, compte Invité, mises à jour, chiffrement,
  **fichier hosts** et **serveurs DNS**), la liste des ports à l'écoute, et les **extensions de
  navigateur** installées (celles aux droits étendus sont signalées). Chaque point renvoie au réglage Windows.
- **Vulnérabilités** : un **scan de vulnérabilités de ce PC** — correctifs de sécurité Windows
  manquants, logiciels en **fin de vie** (Flash, QuickTime, vieux Java…), et **réglages à renforcer**
  (SMBv1, LLMNR, NBT-NS, NTLMv1, bureau à distance, compte Invité, exécution automatique). Chaque
  point faible propose une **correction en un clic**, appliquée seulement après votre accord
  (fenêtre Windows UAC) ; rien n'est modifié sans vous. Un bouton **« Tout corriger »** applique
  d'un coup, en un seul UAC, les corrections sûres. Lecture seule tant que vous ne corrigez pas.
- **Défenses** : des **tests sûrs, non offensifs**, de vos protections — rien n'attaque le réseau ni
  un autre appareil. Il **teste l'antivirus** avec le fichier de test standard **EICAR** (inoffensif) et
  vérifie qu'il le neutralise ; confirme **activement** quels services de ce PC sont ouverts au réseau
  (pare-feu + ports à l'écoute, vérifiés par une vraie connexion) ; explique **« ce qu'un attaquant
  tenterait »** pour chaque faiblesse, avec la parade ; et propose un **audit approfondi de vos propres
  appareils** (scan complet des ports, versions des services, certificats TLS, configurations faibles —
  Telnet, admin en clair, base de données exposée, caméra…), derrière une **case d'autorisation** à
  cocher. Il vérifie aussi si un **mot de passe est compromis** dans des fuites connues (base Have I Been
  Pwned) sans que le mot de passe quitte le PC : seuls les 5 premiers caractères de son empreinte SHA-1
  sont envoyés (**k-anonymity**). C'est de la **reconnaissance active en lecture seule** : jamais d'attaque,
  de déni de service, d'usurpation (ARP/LLMNR), ni d'essai de mots de passe sur un appareil.
- **Veille** : surveillance de fond (même fenêtre fermée). Elle alerte — journal + bulle de
  notification — quand un **nouvel appareil inconnu** rejoint le réseau, quand l'**antivirus ou le
  pare-feu s'arrête**, quand un **nouveau port s'ouvre** au réseau, ou quand une **nouvelle
  persistance** apparaît (programme au démarrage, tâche planifiée, service, ou **nouveau compte
  administrateur**), ou quand un **audit réseau approfondi hebdomadaire** découvre une **nouvelle
  faiblesse** sur un appareil du réseau (diff par rapport à une référence). On y active aussi, en option,
  un **nettoyage** et un **rapport de sécurité automatiques** chaque semaine (désactivés par défaut).
  Elle ne fait que lire ; elle ne modifie aucun réglage de sécurité.
- **Bureau** : les actions et réglages des casiers (voir ci-dessous).

> L'audit et la sécurité regardent uniquement **cette** machine et ne modifient rien tout seuls :
> c'est un bilan défensif, pas un outil d'attaque.

## Couleurs de l’écran en direct

Dans **Matériel**, activez l’interrupteur « Couleurs de l’écran en direct ». Le bouton
**Écran principal** permet de passer d’un moniteur à l’autre. Les cinq pastilles montrent
les couleurs de gauche à droite. Les nombres entre parenthèses indiquent le nombre de LED
ou de zones pilotées. L’icône de notification donne aussi accès à **Éclairage de l’écran**.
Le réglage est conservé lors des prochains démarrages de Desktop App.

La synchronisation utilise l’éclairage dynamique de Windows 11. Si la carte affiche
« En attente de priorité », ouvrez **Éclairage dynamique Windows**, activez l’éclairage
puis placez **Desktop App · Éclairage** en tête dans **Contrôle de la lumière d’arrière-plan**.
Vérifiez aussi les réglages individuels des appareils. Une application au premier plan peut
prendre la main si cette priorité est activée dans Windows. Désactiver la synchronisation
dans Desktop App libère les appareils.

Le calcul s’effectue localement sur un échantillon de 80 × 45 pixels du moniteur sélectionné.
Les images ne sont ni enregistrées ni envoyées. Les contenus protégés peuvent apparaître
noirs. L’application recherche périodiquement les appareils qui viennent de se connecter.
Sur le Yeti GX, seules les LED décoratives sont utilisées. Les commandes audio restent indépendantes.

## Les casiers du bureau

- **Casiers par catégorie** : au premier lancement, le bureau est trié tout seul
  (Applications, Dossiers, Documents, Images, Audio et vidéo, Scripts, Archives, Système, Divers).
  Un nouveau fichier posé sur le bureau arrive automatiquement dans le bon casier.
- **Rien n'est déplacé** : les fichiers restent dans le dossier Bureau. Desktop App masque simplement
  l'affichage d'origine de Windows et le rétablit quand on le quitte.
- **Casiers libres** : glissez-y n'importe quel fichier ou dossier (c'est une référence, le fichier ne bouge pas).
  Un casier libre peut avoir une **règle de rangement automatique** (extensions ou mots du nom).
- **Portails de dossier** : un casier qui montre en direct le contenu d'un dossier.
  Y déposer un fichier le déplace réellement dans ce dossier (annulable avec Ctrl+Z dans l'Explorateur).
- **Fichiers récents**, **liste de tâches**, **note** et **horloge** : quatre casiers « widgets ».
- **Affichage en icônes ou en liste**, filtre par frappe, sélection multiple, raccourcis clavier.
- **Hauteur automatique** : un casier de fichiers prend juste la place de son contenu (désactivable
  dans son menu *Affichage*, ou en réglant sa hauteur à la main).
- **Recherche rapide** (`Alt+Espace`) : casiers, menu Démarrer, Documents, Téléchargements,
  calculatrice (`12*7`) et recherche web en dernier résultat.
- **Dispositions enregistrées** : mémorisez et restaurez l'emplacement de tous les casiers.
- **Verrouillage** des casiers contre les déplacements accidentels.
- **Double-clic sur le fond d'écran** : masque ou réaffiche tous les casiers.
- **Vrai menu contextuel de Windows** sur chaque élément (Ouvrir avec, Envoyer vers, Propriétés…).
- Les casiers restent collés au bureau : ils ne passent jamais devant vos fenêtres et restent
  visibles avec `Win+D`.

## Utilisation

| Action | Geste |
| --- | --- |
| Ouvrir un élément | double-clic, ou Entrée |
| Sélectionner plusieurs éléments | Ctrl+clic, Maj+clic, Ctrl+A |
| Filtrer un casier | cliquer dans le casier puis taper (ou la loupe, ou Ctrl+F) ; Échap pour annuler |
| Naviguer au clavier | flèches ; Suppr = Corbeille après confirmation ; F2 = renommer |
| Changer un élément de casier | le glisser vers un autre casier, ou clic droit → *Déplacer vers le casier* |
| Déplacer un casier | glisser son titre (ou une zone vide du casier) ; `Alt` enfoncé = sans aimantation |
| Redimensionner | glisser un bord ou un coin du bas |
| Replier / déplier | double-clic sur le titre ; un casier replié s'ouvre au survol |
| Options d'un casier | clic droit sur son titre ou sur une zone vide (nom, couleur, icônes ou liste, tri, règle) |
| Menu général | icône Desktop App dans la zone de notification (clic droit) |
| Paramètres | menu général → *Paramètres…*, ou relancer le raccourci du bureau |

Suppr sur un élément épinglé (référence dans un casier libre) le retire simplement du casier ;
sur un vrai fichier du bureau ou d'un portail, il l'envoie à la Corbeille après confirmation.

## Ligne de commande

```
DesktopApp.exe                  ouvre la fenêtre principale ; si l'app tourne déjà, la ramène au premier plan
DesktopApp.exe --background      démarre l'app sans ouvrir la fenêtre (utilisé au démarrage de Windows)
DesktopApp.exe --hub             ouvre la fenêtre principale de l'instance en cours
DesktopApp.exe --quit            ferme proprement l'instance en cours
DesktopApp.exe --search          ouvre la recherche rapide
DesktopApp.exe --toggle          masque / affiche les casiers
DesktopApp.exe --menu            ouvre le menu général sous la souris
DesktopApp.exe --settings        ouvre les Paramètres des casiers
DesktopApp.exe --restore-icons   réaffiche les icônes Windows (secours après un plantage)
```

## Fichiers

- `DesktopApp.exe` : l'application (portable, aucun installeur). Raccourcis « Desktop App » sur le
  bureau et dans le menu Démarrer.
- `%AppData%\Desktop App\config.json` : casiers, positions, réglages. `log.txt` au même endroit.
- Désinstaller : quitter Desktop App, décocher *Lancer au démarrage* dans les Paramètres,
  supprimer ce dossier, le raccourci du bureau et `%AppData%\Desktop App`.

## Compiler

Aucun SDK à installer : le script utilise le compilateur C# livré avec Windows (.NET Framework 4.x).

```powershell
.\build.ps1
```

Le script ferme d'abord l'instance en cours (`--quit`), régénère l'icône si besoin, puis produit `DesktopApp.exe`.

La variante `.\build.ps1 -Stage` prépare une copie dans `dist\lightsync` en laissant le bureau ouvert.
Le code d’éclairage requiert les métadonnées WinRT de Windows 11 à la compilation.
Pour reconstruire le petit paquet d’identité nécessaire au fonctionnement en arrière-plan,
utilisez `MakeAppx.exe pack /o /nv /d lighting\identity /p dist\lightsync\DesktopApp.Lighting.msix` avec le SDK Windows. Conservez le même éditeur et signez l’exécutable
et le paquet avec le certificat existant du projet. Enregistrez le paquet pour le compte
utilisateur avec `Add-AppxPackage -Path .\dist\lightsync\DesktopApp.Lighting.msix -ExternalLocation (Get-Location).Path`, en indiquant le dossier qui contient DesktopApp.exe et assets.
Cet enregistrement est propre au poste. Après mise à jour du seul exécutable au même endroit,
le paquet déjà enregistré est réutilisé. La version portable seule ne donne pas la priorité en arrière-plan.

Les tests de couleurs se lancent avec `.\lighting\test.ps1`.
L’option `-Live` vérifie aussi la lecture de chaque écran et le démarrage du moteur.
Le programme de test sans identité Windows peut signaler une attente de priorité.

Relancez ensuite l'application par son raccourci ou depuis l'Explorateur. Lancée depuis un outil qui tourne
dans un paquet Windows (c'est le cas de l'application Claude), elle écrirait ses réglages dans le dossier
privé de ce paquet et serait fermée en même temps que lui.

| Fichier | Rôle |
| --- | --- |
| `src/App.cs` | démarrage, gestion des casiers, zone de notification, dispositions, fenêtre principale, lien avec le bureau Windows |
| `src/Hub.cs`, `src/Ui.cs` | fenêtre principale à onglets et briques d'interface (cartes, boutons, interrupteurs) dans les couleurs des casiers |
| `src/Booster.cs` | onglet Accélérateur : mémoire des programmes, fermeture, démarrage de Windows, impact au démarrage (journal Diagnostics-Performance, CLI `--boot-perf`) |
| `src/Hardware.cs` | onglet Matériel : santé disque SMART, usure batterie, inventaire des périphériques (WMI) et liens vers le logiciel du constructeur |
| `src/CleanerPage.cs`, `src/Clean*.cs` | onglet Nettoyeur et son moteur (analyse et suppression, garde-fous, jamais de jonction suivie) |
| `src/Drivers.cs` | onglet Pilotes (pilotes installés, périphériques en défaut, Windows Update) |
| `src/Network.cs` | onglet Réseau (connexions en direct, alertes, blocage pare-feu) et moteur de surveillance |
| `src/Lan.cs` | onglet Réseau local (découverte ARP des appareils, ports exposés, audit Wi-Fi) |
| `src/Proxy.cs` | onglet Proxy & VPN : liste des proxys WebShare (API), relais local authentifié, proxy système Windows (sans admin, réversible), détection et lancement des VPN installés ; secrets chiffrés DPAPI |
| `src/Security.cs` | onglet Sécurité (vérification des signatures Authenticode, antivirus et pare-feu) |
| `src/Audit.cs` | onglet Audit (posture de sécurité du PC et ports à l'écoute, lecture seule) |
| `src/Vuln.cs` | onglet Vulnérabilités (correctifs manquants, logiciels en fin de vie, durcissement avec corrections un clic appliquées en élevé par `--harden`) |
| `src/Defenses.cs` | onglet Défenses : tests sûrs (antivirus EICAR, exposition active de ce PC, pédagogie attaque/parade) et **audit approfondi** en lecture seule des appareils du réseau (scan de ports, bannières, certificats TLS, configurations faibles) ; outils en ligne de commande `--eicar-test` et `--deep-audit` |
| `src/Watch.cs` | onglet Veille et moteur de surveillance de fond (nouvel appareil, protection coupée, nouveau port) |
| `src/Storage.cs`, `src/StoragePage.cs` | onglet Stockage (gros fichiers, doublons SHA-256, programmes installés) |
| `src/Report.cs` | génération du rapport de sécurité HTML |
| `src/SysTools.cs` | mesures système (processeur, mémoire, disque, réseau), formats français |
| `src/BoxWindow.cs` | fenêtre d'un casier (icônes ou liste, sélection, filtre, glisser-déposer, tâches, horloge) |
| `src/SearchWindow.cs` | recherche rapide |
| `src/Settings.cs` | fenêtre Paramètres |
| `src/Shell.cs` | icônes, menu contextuel de l'Explorateur, opérations sur les fichiers, fichiers récents |
| `src/Model.cs` | configuration, catégories, couleurs, règles |
| `src/Native.cs` | appels à l'API Windows |
| `src/Dialogs.cs` | boîte de saisie, style des barres de défilement |
| `tools/make-icon.ps1` | dessine l'icône de l'application |

## Limites connues

- Les casiers sont nets à 100 % d'échelle d'affichage ; sur deux écrans réglés à des échelles
  différentes, l'écran secondaire peut être légèrement flou.
- Le menu d'une sélection multiple est simplifié (ouvrir, déplacer, retirer, Corbeille) ; le menu
  complet de Windows n'est proposé que pour un seul élément.
- La recherche dans Documents et Téléchargements s'arrête à deux niveaux de sous-dossiers.
- Un second petit processus `DesktopApp.exe --guard` (le « gardien ») surveille l'application : si elle
  est arrêtée de force (gestionnaire des tâches, outil d'optimisation…), il rétablit les icônes Windows
  et la relance. Si les deux processus sont tués en même temps, le bureau reste vide : relancez
  Desktop App depuis le menu Démarrer, ou exécutez `DesktopApp.exe --restore-icons`.
