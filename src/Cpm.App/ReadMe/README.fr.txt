Profile Manager for Claude
==========================

Retrouvez tous vos comptes Claude sur un même ordinateur. Ouvrez le bon compte, protégez vos sessions
locales, transférez-les sur un nouveau PC et libérez l’espace que Claude occupe inutilement. Toute
modification demande votre confirmation.

Application non officielle, développée indépendamment d’Anthropic.


Fonctions
---------
- Profils : chaque profil dispose de sa propre instance de Claude Desktop avec son compte, ses
  discussions, ses sessions et ses paramètres. Vous pouvez ajouter, renommer, recolorer ou supprimer un
  profil. Chaque profil a un raccourci sur le Bureau et dans le menu Démarrer (« Claude <nom> »).
- Sessions : retrouvez les sessions locales de Claude Code de chaque profil, qu’elles viennent de
  l’onglet Code ou du terminal. Vous pouvez voir lesquelles Claude supprimera bientôt en fin de période
  de conservation, les ouvrir, les exporter ou les sauvegarder.
- Sauvegarde et transfert : enregistrez des profils ou des sessions individuelles dans un fichier .cpm,
  avec un mot de passe si vous le souhaitez. Restaurez une sauvegarde dans un nouveau profil, dans un
  profil existant ou en remplacement d’un profil. Le transfert vers un autre PC permet de regrouper les
  profils dans une archive puis de les en extraire sur le nouveau PC, même si le nom d’utilisateur ou les
  lettres de lecteur changent.
- Nettoyage : mesurez l’espace occupé par les caches, les journaux, les anciennes versions et les
  anciennes sessions de Claude. Cochez les éléments à nettoyer.
- Diagnostic : vérifiez l’installation de Claude, les raccourcis, les sessions enregistrées dans le
  mauvais dossier et celles que Claude supprimera bientôt. Le bouton « Réparer » apparaît lorsqu’une
  réparation est possible. Le rapport copié exclut le dossier personnel, les adresses e-mail et le nom
  d’utilisateur.


Protection des données
----------------------
- L’application ne lit jamais vos jetons de connexion ni vos mots de passe. Seule la copie complète pour
  ce PC inclut les données de connexion et exige un mot de passe.
- Elle ne déplace et ne supprime jamais les dossiers du profil principal.
- Les profils et sessions supprimés restent en quarantaine pendant 7 jours pour pouvoir être récupérés.
  Il en va de même pour certains éléments nettoyés : restes de profils supprimés, anciens lanceurs,
  anciens dossiers de sauvegarde et anciennes sessions. Les caches, journaux, fichiers temporaires,
  anciennes versions de Claude Code, anciens historiques d’annulation et anciennes sauvegardes
  automatiques sont supprimés immédiatement. Chaque ligne de la page de nettoyage précise le traitement
  prévu. Pour vider définitivement la quarantaine avant l’échéance, sélectionnez les éléments supprimés
  conservés pour annulation et saisissez leur nombre.
- Tant que Claude est ouvert pour un profil, l’application ne modifie pas les données de ce profil. Seuls
  les anciens journaux peuvent alors être nettoyés. Fermez d’abord Claude avec le bouton « Fermer ».
- Vos discussions sont conservées en ligne dans votre compte Claude. Pour en conserver une copie sur ce
  PC, utilisez l’exportation officielle de Claude.


Configuration requise
---------------------
- Windows 10 ou 11 avec Claude Desktop installé depuis le Microsoft Store ou avec le programme
  d’installation autonome. Ouvrez Claude une fois avant d’ajouter des profils.
- Environ 200 MB d’espace libre pour l’application, plus de l’espace pour les sauvegardes.


Premiers pas
------------
1. Fermez Claude.
2. Lancez Profile Manager for Claude. Au premier démarrage, l’application détecte les profils, propose
   d’importer ceux créés avec les anciens scripts et suggère un dossier de sauvegarde.
3. Ajoutez un profil, ouvrez-le avec son raccourci et connectez-vous au compte qu’il doit utiliser.
4. Faites une première sauvegarde dans l’onglet consacré à la sauvegarde et au transfert.

Vous pouvez utiliser l’application depuis son dossier ou l’installer pour votre compte utilisateur depuis
À propos > Installer sur ce PC. Une fois l’application installée, ses raccourcis fonctionnent même si
vous déplacez ou supprimez le fichier téléchargé.


Emplacement des fichiers
------------------------
- Paramètres, liste des profils, historique d’activité et quarantaine :
  %LOCALAPPDATA%\ClaudeProfileManager
- Sauvegardes : le dossier de votre choix, par défaut « Claude Backups » sur un lecteur disposant d’assez
  de place.
- Les fichiers de chaque profil restent à l’emplacement choisi par Claude.


Transfert vers un nouveau PC
----------------------------
1. Sur le nouveau PC, installez Claude, ouvrez-le une fois, puis fermez-le.
2. Installez cette application.
3. Copiez le fichier de sauvegarde (.cpm) sur le nouveau PC.
4. Ouvrez-le avec cette application. Dans l’onglet de sauvegarde et de transfert, choisissez le transfert
   vers un autre PC, puis l’extraction de l’archive.
5. Connectez-vous à chaque profil avec son compte d’origine.
6. Transférez les dossiers de vos projets ou indiquez leur emplacement lors de l’extraction.
Le transfert des sessions Cowork n’a pas encore été testé.


Licence
-------
Profile Manager for Claude, par Philip Droubi - https://github.com/Philip-Droubi
Copyright (C) 2026 Philip Droubi. Logiciel libre et open source sous licence publique générale GNU,
version 3 uniquement, avec des conditions additionnelles (section 7). Consultez LICENSE.txt et
NOTICE.txt. « Claude » est une marque d’Anthropic. Anthropic n’a pas créé cette application, ne
l’approuve pas et n’en assure pas l’assistance.

Le guide se trouve dans les conseils et questions fréquentes. Dans À propos, vous pouvez récupérer les
sauvegardes et les sessions supprimées pendant 7 jours.
