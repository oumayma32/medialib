# MediaLib

Application de gestion de médiathèque : API REST ASP.NET Core + Blazor WebAssembly, EF Core (SQLite), Identity, JWT, **système multi-agents local** et **notifications WhatsApp**.

## Lancer

```powershell
dotnet restore
dotnet build
dotnet test
dotnet run --project MediaLib.Api
dotnet run --project MediaLib.Web
```

API : `https://localhost:7100/scalar/v1` — Site : `https://localhost:7200`.
Comptes de test (Development) : `membre@medialib.tn / Membre123!`, `biblio@medialib.tn / Biblio123!`, `admin@medialib.tn / Admin123!`.
La base de développement est `medialib.v4.db` (recréée automatiquement).

## Système d'agents (100 % local)

Un **agent central** dialogue avec l'utilisateur et délègue à six agents spécialisés. Chaque agent possède ses outils et ne les voit que si le rôle de l'utilisateur l'autorise.

| Agent | Rôle | Accès |
|---|---|---|
| `catalogue` | recherche, détails, création de livre, ajustement de stock | lecture : tous ; écriture : personnel |
| `emprunts` | mes emprunts et emprunter (membre uniquement) ; retards, retours, pénalités (personnel) | membre ; personnel |
| `communication` | WhatsApp : journal, aperçu des rappels, envoi, test, configuration du numéro | membre ; personnel |
| `utilisateurs` | comptes, rôles, activation | administrateur |
| `analyse` | statistiques, alertes de stock | personnel |
| `controle` | vérification ISBN, téléphone, dates, prix | tous |

Principes de sécurité :

* le modèle ne reçoit que les outils autorisés pour le rôle de l'utilisateur ; l'identité vient du JWT, jamais des arguments ;
* **toute action d'écriture est mise en attente** (10 minutes) et n'est exécutée qu'après un clic de confirmation de l'utilisateur, avec nouvelle vérification des droits et des saisies ;
* les résultats d'outils sont traités comme des données (anti injection de prompt) ;
* budget d'appels d'outils par demande, limitation de débit, journal d'audit de chaque appel (page **Agents et WhatsApp**).

Modèle local : [Ollama](https://ollama.com). Installer puis `ollama pull qwen2.5:7b` (réglable dans `Agents:Modele`, `qwen2.5:3b` pour un PC modeste). Sans Ollama, l'agent central bascule automatiquement sur un moteur à règles.

Le personnel (bibliothécaire et administrateur) n'emprunte pas : emprunter, « Mes emprunts », les avis et les recommandations personnalisées sont réservés aux membres (politique `PeutEmprunterLivre`). Le personnel gère le suivi des emprunts et les retours.

## Notifications WhatsApp

Événements gérés par l'agent Communication (service d'arrière-plan + déclencheurs) :

| Destinataire | Message |
|---|---|
| Membre | confirmation d'emprunt avec **frais** et **date limite** ; rappels à J-3, J-1 et le jour J ; alerte de retard (J+1 puis chaque semaine) avec la pénalité ; confirmation de retour |
| Bibliothécaire | point du jour (à rendre, retards, titres sans exemplaire) ; livre non rendu depuis 30 jours ; pénalité à encaisser |
| Administrateur | compte verrouillé après des échecs de connexion |

Règles : consentement explicite (case à cocher), numéro validé et normalisé (+216 mobile : 2, 4, 5 ou 9), pas de doublon (clé unique par message), messages proactifs entre 8 h et 20 h (heure de Tunis), 3 tentatives avec attente croissante, numéros masqués dans le journal.

Modes (`WhatsApp:Mode`) :

* `Simulation` (défaut) : aucun envoi, les messages apparaissent dans le journal (statut « Simulee »).
* `CloudApi` : API officielle WhatsApp Business Cloud (Meta). Renseigner `WhatsApp:PhoneNumberId` et `WhatsApp:Token` par `dotnet user-secrets`. Les messages proactifs exigent des **modèles approuvés** : la page *Agents et WhatsApp* liste les 7 modèles à créer (nom, texte, variables).

## Tarifs

Frais d'emprunt par livre (`PrixMillimes`, en dinars tunisiens avec 3 décimales) copiés sur l'emprunt ; pénalité de retard par jour dans `Tarifs:PenaliteParJourMillimes` (défaut 0,200 TND).

## Contrôles de saisie

Serveur et client (mêmes règles, partagées) : ISBN-10/13 avec clé de contrôle et correction proposée, année de 1400 à l'année prochaine, exemplaires 1 à 1000, prix 0 à 500 TND, noms (lettres, espaces, apostrophes, tirets), e-mail, numéro WhatsApp, dates 2000–2100 avec début ≤ fin, images (type réel vérifié, 2 Mo). Les outils des agents réutilisent exactement ces contrôles.
"# medialib" 
