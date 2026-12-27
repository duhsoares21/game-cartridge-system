# Como montar um disquete-cartucho (formato GCS v1)

Este guia descreve **tudo o que precisa existir no disquete** para o Game Cartridge System reconhecê-lo.
A especificação técnica completa está em `Specs/SPEC-002-Cartridge-Format.md`.

---

## 1. Estrutura do disquete

Tudo fica dentro de uma pasta `GCART` na raiz do disco:

```
A:\
└── GCART\
    ├── cartridge.json   ← OBRIGATÓRIO  metadados
    ├── banner.jpg       ← OBRIGATÓRIO  faixa do topo da tela Game
    ├── label.jpg        ← OBRIGATÓRIO  adesivo do disquete (aba Cartridges)
    ├── logo.png         ← OBRIGATÓRIO  logo com transparência (tela de launch)
    ├── bg.jpg           ← opcional     fundo da tela de launch
    └── theme.mp3        ← opcional     som (sfx ou bgm)
```

- Os **nomes dos arquivos são livres**: o `cartridge.json` diz qual arquivo é qual. Os nomes acima são só a recomendação.
- Arquivos podem ficar em subpastas de `GCART` (ex.: `art/banner.jpg`).
- Qualquer coisa fora de `GCART` é ignorada. **Nada no disquete é executado**: um `.exe` no disco nunca roda.

## 2. Imagens e áudio

| Arquivo | Obrigatório | Formatos aceitos | Tamanho em pixels | Peso recomendado |
|---|---|---|---|---|
| **banner** | sim | `.jpg` `.jpeg` `.png` | **1850 × 500** (3,7:1) | até 250 KB |
| **label** (adesivo) | sim | `.jpg` `.jpeg` `.png` | **660 × 510** (proporção da etiqueta 69,85 × 53,975 mm) | até 100 KB |
| **logo** | sim | **`.png` com transparência** | até **1200 × 400** | até 150 KB |
| **background** | não | `.jpg` `.jpeg` `.png` | **1920 × 1080** | até 300 KB |
| **áudio** | não | `.wav` `.mp3` `.m4a` `.aac` `.wma` | — | até 600 KB |

Observações:
- O launcher confere a **assinatura real** das imagens: um arquivo renomeado para `.jpg` que não é JPEG é rejeitado.
- Sem `background`, a tela de launch usa o fundo padrão do software, com o logo por cima.
- Nenhum arquivo pode passar de 3 MB.
- **Dica de espaço:** para música de fundo (`bgm`), use MP3 ou M4A **mono, 64–96 kbps**. 600 KB em 64 kbps dão cerca de 75 segundos de loop.

### Orçamento do disquete (1,44 MB ≈ 1.423 KB úteis)

```
cartridge.json   <  10 KB
banner           ≤ 250 KB
label            ≤ 100 KB
logo             ≤ 150 KB
background       ≤ 300 KB
áudio            ≤ 600 KB
TOTAL            ≤ 1,40 MB
```

---

## 3. O `cartridge.json`

### Exemplo completo

```json
{
  "formatVersion": 1,
  "cartridgeId": "STARFIELD-001",
  "game": {
    "name": "Starfield",
    "description": "Beyond the reaches of known space, humanity ventures into the unknown. Explore. Discover. Write your legacy among the stars.",
    "developer": "Bethesda Game Studios",
    "publisher": "Bethesda Softworks",
    "releaseDate": "2023-09-06",
    "genre": "Action / RPG"
  },
  "origin": {
    "platforms": ["steam", "xbox"],
    "ids": ["1716740", "BethesdaSoftworks.ProjectGold_3275kfvn8vcwc!Game"]
  },
  "artwork": {
    "banner": "banner.jpg",
    "label": "label.jpg",
    "logo": "logo.png",
    "background": "bg.jpg"
  },
  "audio": {
    "file": "theme.mp3",
    "mode": "bgm",
    "volume": 0.8
  },
  "appearance": {
    "primaryColor": "#FFFFFF",
    "secondaryColor": "#0B1A33",
    "accentColor": "#4EA1FF"
  }
}
```

### Exemplo mínimo (só o obrigatório)

```json
{
  "formatVersion": 1,
  "cartridgeId": "CP2077-001",
  "game": { "name": "Cyberpunk 2077" },
  "origin": { "platforms": ["steam"], "ids": ["1091500"] },
  "artwork": { "banner": "banner.jpg", "label": "label.jpg", "logo": "logo.png" }
}
```

Salve o arquivo em **UTF-8**. Maiúsculas e minúsculas nos nomes dos campos não importam, e campos desconhecidos são ignorados.

### Referência de campos

#### Raiz

| Campo | Obrigatório | Tipo | Regra |
|---|---|---|---|
| `formatVersion` | **sim** | número | Sempre `1`. |
| `cartridgeId` | **sim** | texto | 1 a 64 caracteres: letras, números, `.` `_` `-`; começa com letra ou número. **Único por disquete físico** (ex.: `CP2077-001`, `CP2077-002`). |
| `game` | **sim** | objeto | Ver abaixo. |
| `origin` | **sim** | objeto | Ver abaixo. |
| `artwork` | **sim** | objeto | Ver abaixo. |
| `audio` | não | objeto | Ver abaixo. |
| `appearance` | não | objeto | Ver abaixo. |

#### `game`

| Campo | Obrigatório | Regra | Onde aparece |
|---|---|---|---|
| `name` | **sim** | até 128 caracteres | título grande, adesivo, "PRESS TO LAUNCH …" |
| `description` | não | até 1000 caracteres | texto abaixo do Cartridge ID |
| `developer` | não | até 128 caracteres | coluna de detalhes |
| `publisher` | não | até 128 caracteres | coluna de detalhes |
| `releaseDate` | não | `AAAA`, `AAAA-MM` ou `AAAA-MM-DD` | exibido como `SEP 06, 2023` |
| `genre` | não | até 128 caracteres, texto livre | ex.: `Action / RPG` |

Valores opcionais inválidos (ex.: data `06/09/2023`) não invalidam o cartucho: são ignorados e geram um aviso.

#### `origin` (lojas)

Duas listas **paralelas**: a posição 0 de `platforms` corresponde à posição 0 de `ids`, e assim por diante. As duas listas devem ter o mesmo tamanho.

| Campo | Obrigatório | Regra |
|---|---|---|
| `platforms` | **sim** | lista de `steam`, `xbox`, `epic`, `direct` (1 a 16 itens) |
| `ids` | **sim** | lista com o identificador do jogo em cada loja, na mesma ordem |

Formato do id em cada loja:

| Plataforma | O que colocar em `ids` | Exemplo | Onde encontrar |
|---|---|---|---|
| `steam` | AppID numérico | `1091500` | URL da loja: `store.steampowered.com/app/1091500/...` |
| `xbox` | AUMID: `PackageFamilyName!AppId` | `BethesdaSoftworks.ProjectGold_3275kfvn8vcwc!Game` | PowerShell: `Get-StartApps` lista o AppID de cada app instalado |
| `epic` | AppName da Epic | `Fortnite` | arquivos `.item` em `C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests` (campo `AppName`) |
| `direct` | nome lógico, nunca um caminho | `quake` | no primeiro Play o launcher pede para você localizar o `.exe`; fica salvo só neste PC (`databasedirect-games.json`) |

- O app detecta em quais dessas lojas o jogo está **instalado**. Se estiver em mais de uma, aparece um seletor de loja perto do Play.
- Uma plataforma desconhecida (ex.: `gog`) é ignorada com aviso, mas é preciso pelo menos uma suportada.
- **Steam, Xbox, Epic e direct** abrem jogos.

#### `artwork`

| Campo | Obrigatório | Regra |
|---|---|---|
| `banner` | **sim** | imagem `.jpg`/`.jpeg`/`.png`, 1850 × 500 |
| `label` | **sim** | imagem `.jpg`/`.jpeg`/`.png`, 660 × 510 |
| `logo` | **sim** | **`.png`** com transparência |
| `background` | não | imagem `.jpg`/`.jpeg`/`.png`, 1920 × 1080 |

Os caminhos são **relativos à pasta `GCART`** e não podem ter letra de drive (`C:`), `\\`, `/` ou `\` no início, `..` nem `:`.

#### `audio`

| Campo | Obrigatório | Regra |
|---|---|---|
| `file` | **sim** (se `audio` existir) | `.wav` `.mp3` `.m4a` `.aac` `.wma` |
| `mode` | não | `"sfx"` (padrão): toca **uma vez** quando o cartucho aparece. `"bgm"`: toca **em loop** enquanto o cartucho estiver inserido. |
| `volume` | não | de `0.0` a `1.0` (padrão `1.0`), multiplicado pelo volume do app |

Durante o launch e com o jogo rodando não há som. A `bgm` volta quando o jogo fecha, se o disco ainda estiver no drive. Se `audio` for informado, o arquivo **precisa existir**.

#### `appearance`

| Campo | Obrigatório | Regra | Uso |
|---|---|---|---|
| `accentColor` | não | `#RRGGBB` | cor do disquete na aba Cartridges e dos destaques do launcher (botão Play, títulos de detalhes) |
| `primaryColor` | não | `#RRGGBB` | reservado para temas |
| `secondaryColor` | não | `#RRGGBB` | reservado para temas |

Se uma cor deixar o texto ilegível sobre o fundo escuro, o launcher a clareia automaticamente.

---

## 4. Criando o cartucho

O jeito mais fácil é o **Cartridge Writer** (`GameCartridge.Writer.exe`, também no menu da bandeja do launcher):
preencha o jogo, as lojas e os arquivos, confira as prévias (launcher, disquete e etiqueta impressa), escolha o drive e
clique em **WRITE CARTRIDGE**. Ele valida tudo, grava só a pasta `GCART` e confere cada arquivo lido de volta.

- **SAVE FOLDER...** salva a pasta do cartucho para você copiar para uma imagem do VFD.
- **LABELS...** exporta a etiqueta frontal e a lombada (PNG e PDF a 600 DPI, com marcas de corte).
- **CREATE STICKER FROM BANNER** gera o `label` (660 × 510) a partir do centro do banner.
- **Templates** guardam o jogo inteiro; ao carregar, o próximo número (`-002`, `-003`…) é atribuído.

Pela linha de comando:

```bash
GameCartridge.Cli.exe create --name "Cyberpunk 2077" --origin steam --id 1091500 --banner banner.jpg --label label.jpg --logo logo.png --out .Cyberpunk2077
```

```bash
GameCartridge.Cli.exe write A: .Cyberpunk2077
```

```bash
GameCartridge.Cli.exe label .Cyberpunk2077 --out .abels
```

```bash
GameCartridge.Cli.exe preview .Cyberpunk2077
```

### Virtual carts (sem disquete)

Um **virtual cart** (`.vcart`) é o cartucho inteiro em um único arquivo, com a mesma pasta `GCART` dentro. Dê dois
cliques e o jogo abre no launcher; no Explorer, o ícone é um disquete com a cor e o `label` do jogo.

- **No Writer:** preencha o cartucho e clique em **SAVE VIRTUAL CART**. O arquivo vai para `Documentos\Virtual Carts`.
- **De um cartucho que você já tem:** na aba **Cartridges**, clique com o botão direito e escolha **Create virtual cart**.
- **Pela linha de comando:**

  ```bash
  GameCartridge.Cli.exe pack A: --out Starfield.vcart
  ```

A aba **Virtual Carts** mostra todos. O launcher precisa ter sido aberto uma vez para o Windows reconhecer a extensão.
O limite de 1,44 MB não vale para virtual carts, mas o de 3 MB por arquivo sim.

## 5. Testando com o VFD

1. Crie uma imagem de disquete **1,44 MB** formatada em **FAT12**.
2. Copie a pasta `GCART` para a raiz da imagem.
3. Antes de gravar, valide a pasta no PC (exemplo com a pasta em `D:\Cartuchos\Starfield`, contendo `GCART`):

   ```bash
   src\GameCartridge.Cli\bin\Debug\net10.0-windows10.0.19041.0\GameCartridge.Cli.exe validate D:\Cartuchos\Starfield
   ```

   O comando mostra erros, avisos e o espaço ocupado no disquete. Código de saída: `0` válido, `1` inválido, `2` não suportado, `3` erro de leitura.
4. Monte a imagem no VFD. Os drives monitorados por padrão são **A:** e **B:**. Se o VFD usar outra letra, edite `%LOCALAPPDATA%\GameCartridge\config.json`:

   ```json
   { "drives": ["A:", "B:", "X:"] }
   ```

5. Com o disco montado, também dá para conferir direto no drive:

   ```bash
   src\GameCartridge.Cli\bin\Debug\net10.0-windows10.0.19041.0\GameCartridge.Cli.exe inspect A:
   ```

## 6. Mensagens de erro e o que significam

| Tela | Causa |
|---|---|
| **UNKNOWN CARTRIDGE** | Não há `GCART\cartridge.json` (disquete comum). |
| **INVALID CARTRIDGE** | JSON quebrado, campo obrigatório faltando, arquivo referenciado ausente, imagem falsa ou caminho inseguro. O detalhe técnico fica na seção expansível. |
| **UNSUPPORTED CARTRIDGE** | `formatVersion` maior que 1. |
| **UNSUPPORTED PLATFORM** | Nenhuma das plataformas é suportada. |
| **UNABLE TO READ CARTRIDGE** | Disco danificado ou o drive perdeu contato. |
