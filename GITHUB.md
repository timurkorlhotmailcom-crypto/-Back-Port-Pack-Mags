# Как выложить мод на GitHub

Репозиторий уже подготовлен: `.gitignore` исключает `build/`, `.buildobj/`, `dist/`, `backups/`,
`bin/`, `obj/`, `*.rsp`, `*.pdb`-мусор и файлы IDE. В репозиторий попадают исходники, `README.md`,
`LICENSE`, `build.py` и оба бандла (`LoadAmmoAnimClient/Motion/BsgClips.bundle` 3.6 МБ и
`ServerModFiles/bundles/manimal/stanags_container.bundle` 19.4 МБ — оба меньше лимита GitHub 100 МБ).

## Вариант 1 — через Git (рекомендуется)

На этом ПК Git не установлен — поставь [Git for Windows](https://git-scm.com/download/win),
затем в папке проекта (`...\LoadAmmoAnimSPT5`):

```powershell
git init -b main
git add .
git commit -m "LoadAmmoAnim 2.8.3 - SPT 5.0 (UNTAR Control backport)"
```

Создай на GitHub пустой репозиторий (без README и .gitignore), затем:

```powershell
git remote add origin https://github.com/<твой-ник>/LoadAmmoAnimSPT5.git
git push -u origin main
```

## Вариант 2 — без Git (через браузер)

1. На GitHub: **New repository** → имя `LoadAmmoAnimSPT5` → Public → Create.
2. На странице пустого репозитория: **uploading an existing file**.
3. Перетащи туда содержимое папки проекта **кроме** `build`, `.buildobj`, `dist`, `backups`, `bin`, `obj`
   (проще всего распаковать `dist\LoadAmmoAnim-2.8.3-source.zip` в отдельную папку и перетащить её
   содержимое — там уже нет лишних файлов).
4. Commit changes.

## Оформление репозитория

- **Description:** `First-person magazine loading/unloading animations for SPT 5.0 (official Tarkov 1.4.0.0 clips, real magazine models, quick-access ammo loading)`
- **Topics:** `spt`, `spt-5`, `escape-from-tarkov`, `bepinex`, `il2cpp`, `mod`, `animation`
- README отображается на главной автоматически.

## Релиз (готовый архив для пользователей)

1. На GitHub: **Releases → Draft a new release**.
2. Tag: `v2.8.3` (создать новый тег от `main`).
3. Title: `LoadAmmoAnim 2.8.3 — SPT 5.0.x`.
4. Прикрепи файл `dist\LoadAmmoAnim-2.8.3.zip` (в архив уже входят обе части мода и README).
   Исходники GitHub приложит сам (Source code zip).
5. Publish release.

В описании релиза можно указать:

```
SPT 5.0.x (EFT 1.3.5.1) / BepInEx 6 IL2CPP
- official Tarkov 1.4.0.0 (UNTAR Control) loading/unloading animations
- real magazine and cartridge models for every magazine family
- inventory can be closed/reopened while loading, sprint cancels loading
- quick-access ammo: bind ammo to slots 4..0, hold the slot key and scroll the wheel
  to choose the magazine, release to load (rounds go in one by one with the animation,
  the slot tile shows the total rounds of that ammo in the inventory)
No required mod dependencies (Continuous Load Ammo is optional).
```

## Если публикуешь на Forge / sp-mod.com

- Required dependencies: **не указывать** (ничего не нужно).
- Optional: `Continuous Load Ammo` (ozen) — по желанию, сборки под SPT 5.0.1 сейчас нет.
- Файл мода: тот же `LoadAmmoAnim-2.8.3.zip` (распаковывается в корень SPT).
