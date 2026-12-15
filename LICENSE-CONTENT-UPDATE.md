# Apace Content Update License

Effective date: 15 December 2026
Copyright © 2026 ApaceProject. All rights reserved.

This is a proprietary, source-available license. It is deliberately
restrictive: it grants no rights to use, copy or build upon the covered
code beyond what is strictly necessary to run it as part of an unmodified
Apace deployment. If you did not receive this code from the ApaceProject
repository, you have no right to possess or use it at all.

## 1. Covered code

This license governs **only** the parts of this repository listed in the
Schedule in section 6 ("the covered code"), which is original work
written for the Minecraft Earth 1.20.4 content update.

It does **not** govern:

- the pre-existing Apace source code, which remains under the repository
  root `LICENSE` (MIT);
- any asset, texture, model, sound, definition or data file authored by
  Mojang Studios or Microsoft (including everything fetched at runtime
  from `bedrock-samples` or the official Mojang distribution endpoints —
  such content is never redistributed by this repository and remains the
  property of its owners);
- any third-party component listed in `NOTICE` files or license headers
  of its own;
- the community-reconstructed Minecraft Earth resource pack that the
  operator supplies or downloads at runtime, which belongs to its
  respective authors.

Where the covered code was introduced as changes into files that
otherwise pre-date the content update, only the changes introduced by
the commits enumerated in the Schedule are covered by this license; the
original lines of those files remain under the repository's MIT license.

## 2. What you may do

You may view the covered code and you may run it, unmodified, as part of
a deployment of this repository obtained from the ApaceProject
repository, for the purpose of operating a private Minecraft Earth server.

That is the complete extent of the rights granted. Anything not
explicitly granted in this section is reserved.

## 3. What you may not do

You may not, in whole or in part, directly or indirectly, for yourself
or through any other person, project, organization, model or automated
process:

1. **Copy or redistribute** the covered code, in source, object or any
   other form, whether verbatim, translated, reformatted, renamed,
   re-indented, obfuscated, or otherwise superficially altered.
2. **Create derivative works** of the covered code, including forks,
   ports, adaptations, merges into other projects, or any work that
   incorporates, embeds or links to it.
3. **Reimplement it.** Using the covered code — its structure,
   architecture, algorithms, data formats, control flow, naming scheme,
   commit history, or any substantial part of its design — as a
   reference, template or basis for writing other software is a breach
   of this license. Reading the covered code to replicate what it does
   elsewhere is not "fair use"; it is the exact activity this clause
   exists to prevent.
4. **Train or improve** any machine learning, artificial intelligence,
   or automated code-generation system on the covered code, nor feed it
   to any model, agent, or service that produces code.
5. **Remove or obscure** this license, the file headers that reference
   it, or any attribution it requires.
6. **Deploy the covered code** outside a deployment described in
   section 2, or provide it as part of any product, service, server
   network or distribution to third parties.

## 4. Termination

Any breach of section 3 terminates all rights granted by this license
immediately and without notice. On termination you must destroy all
copies of the covered code in your possession or control. Code produced
in breach of sections 3.3 or 3.4 is itself a derivative or unauthorized
copy of the covered code and is covered by this license's prohibitions.

## 5. No warranty

The covered code is provided "as is", without warranty of any kind,
express or implied. The authors are not liable for any damages arising
from its use or inability to use it.

## 6. Schedule of covered code

The covered code is:

1. `src/Apace.LauncherUI/Services/ClientContentPackBuilder.cs` — the
   content pack builder and the served-pack injector, in its entirety;
2. `staticdata-extras/tappables/modern/` — the modern tappable
   definitions, in their entirety;
3. every file that the `feat/mce-1.20.4` branch adds under
   `src/Apace.ContentUpdate/`, `src/Apace.LauncherUI/Services/`,
   `src/Apace.ApiServer/`, `repos/Minecraft_Earth_Patcher/` and
   `staticdata-extras/`, where the file carries the header referencing
   this license;
4. the content-update specific changes that the following commits
   introduced into files that otherwise pre-date them:
   `4f53bef` (first wave of 1.20.4 client content),
   `13d93ab` (robust bedrock-samples root detection and served-pack
   tappable injection),
   `865ffde` (modern mobs as plain entities in the served pack),
   and every subsequent commit on the `feat/mce-1.20.4` branch.

Questions about licensing, or requests for a license to reuse this code,
must be directed to the ApaceProject maintainers. Requests will not be
granted to projects that reproduce or reimplement Apace.
