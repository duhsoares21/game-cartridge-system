# O que é o Game Cartridge System

O Game Cartridge System (GCS) traz de volta o gesto de colocar um cartucho para jogar. Ele é um programa para Windows
que transforma disquetes de 3½" em cartuchos dos jogos que você já tem instalados no PC. Você insere o disquete, a
tela do jogo aparece com a arte dele, e o botão **PLAY** abre o jogo pela loja em que ele está instalado.

Quem não tem drive de disquete usa os **virtual carts**: arquivos `.vcart` que guardam o mesmo conteúdo e abrem com
dois cliques.

Este documento descreve a versão 1.2.0.

## O que ele não é

- **O jogo não fica no cartucho.** O cartucho guarda os dados e a arte do jogo e diz em quais lojas ele está. O jogo
  precisa estar instalado no PC.
- **Não é um emulador.** Ele não roda ROMs nem simula um drive de disquete.
- **Não é proteção contra cópia.** O jogo continua abrindo normalmente pela loja, sem o cartucho.

## Como funciona

1. Você insere um disquete ou abre um virtual cart.
2. O launcher lê e valida o conteúdo, vem para a frente e mostra a tela do jogo. Se o cartucho tiver som, ele toca.
3. Você aperta **PLAY**. Uma tela de abertura aparece por 3 segundos, e nesse tempo dá para cancelar.
4. O jogo abre. O launcher acompanha a execução e volta à tela do jogo quando ele fecha.

Se o disquete for retirado durante o jogo, o launcher avisa e o jogo continua. Para abrir de novo pelo launcher, é
preciso recolocar o cartucho.

## Disquete e virtual cart

| | Disquete | Virtual cart |
|---|---|---|
| O que é | Um disquete com a pasta `GCART` | Um arquivo `.vcart` com a mesma pasta dentro |
| Como abrir | Inserir no drive | Dois cliques, ou pela aba Virtual Carts |
| Espaço | 1,44 MB no total | Sem o limite do disquete |
| Limite por imagem ou som | 3 MB | 3 MB |
| Aparência no Windows | Unidade de disco comum | Ícone de disquete com a cor e a arte do jogo |
| Quantos ao mesmo tempo | Um por drive | Um por vez |

Um pode virar o outro: um cartucho da coleção pode ser salvo como virtual cart, e um virtual cart que caiba em 1,44 MB
pode ser gravado em disquete.

## Os três programas

### Launcher (`GameCartridge.exe`)

É o programa principal. Pode ficar aberto na área de notificação, esperando um cartucho.

**Aba Game**

- Mostra banner, título, descrição, gênero, lançamento, publicadora e desenvolvedora.
- Usa a cor definida no cartucho nos destaques da tela.
- Oferece a escolha da loja quando o jogo está instalado em mais de uma.
- Permite alternar entre cartuchos quando há mais de um inserido.

**Aba Cartridges**

- Guarda os cartuchos já lidos neste PC, desenhados como disquetes ou como lombadas em uma estante.
- Tem busca, ordenação por recentes, nome ou mais jogados, e contagem de partidas.
- Marca com um selo os cartuchos que foram abertos como virtual cart.
- Mostra a tela de um cartucho mesmo sem ele inserido, mas o **PLAY** exige o disquete ou o virtual cart.

**Aba Virtual Carts**

- Reúne os arquivos da pasta `Documentos\Virtual Carts` e os que foram abertos de outros lugares.
- Permite abrir, criar, localizar no Explorer e excluir. A exclusão envia o arquivo para a Lixeira.

**Configurações**, no menu do ícone da área de notificação

- Drives monitorados. O padrão é `A:` e `B:`.
- Iniciar com o Windows e continuar aberto ao fechar a janela.
- Janela sempre visível, ação da tecla Esc, som e volume.
- Duração da tela de abertura.
- Impedir que o Windows abra o Explorer ao inserir um cartucho.

### Cartridge Writer (`GameCartridge.Writer.exe`)

É o editor de cartuchos.

- Formulário com os dados do jogo, lojas, imagens, som e cores.
- Prévias da tela do launcher, do disquete e da etiqueta impressa.
- Validação durante a edição, com o espaço ocupado no disquete.
- Criação do adesivo a partir do banner, para quando não há uma arte própria.
- Numeração automática (`-001`, `-002`...) e modelos reutilizáveis.
- Gravação como virtual cart, em disquete ou em uma pasta.
- Conferência de cada arquivo depois de gravar o disquete.
- Etiquetas para impressão, frente e lombada, em PNG e em PDF com marcas de corte.

### Linha de comando (`GameCartridge.Cli.exe`)

| Comando | O que faz |
|---|---|
| `create` | Monta a pasta de um cartucho |
| `write` | Grava um cartucho em disquete e confere o resultado |
| `pack` | Salva um cartucho como virtual cart |
| `label` | Gera as etiquetas para impressão |
| `preview` | Mostra um cartucho no launcher, sem disquete |
| `validate` | Verifica se um cartucho é válido |
| `inspect` | Mostra os dados do cartucho |
| `list` | Lista os arquivos do cartucho e seus tamanhos |
| `watch` | Acompanha a inserção e a retirada de cartuchos |

## Lojas compatíveis

| Loja | Como o jogo é identificado |
|---|---|
| Steam | Número do jogo na loja (AppID) |
| Xbox / Microsoft Store | Identificador do aplicativo no Windows (AUMID) |
| Epic Games | Nome interno do jogo (AppName) |
| Executável local (`direct`) | Um apelido. No primeiro **PLAY**, você indica onde está o `.exe` |

## O que há em um cartucho

| Item | Obrigatório | Uso |
|---|---|---|
| `cartridge.json` | Sim | Dados do jogo, lojas e cores |
| Banner | Sim | Topo da tela do jogo |
| Label | Sim | Adesivo do disquete e ícone do virtual cart |
| Logo | Sim | Tela de abertura |
| Fundo | Não | Tela de abertura |
| Som | Não | Toca uma vez, ou em loop enquanto o cartucho está inserido |

Os tamanhos, os formatos e todos os campos estão em [Como montar um disquete-cartucho](CARTRIDGE-FORMAT.md).

## Segurança e privacidade

- **Nada do cartucho é executado.** Ele só contém dados, imagens e som. Um `.exe` no disquete é ignorado.
- **O conteúdo é validado antes de ser usado**, com limites de tamanho e recusa de caminhos fora da pasta do cartucho.
- **O caminho de um executável local nunca vem do cartucho.** Ele é escolhido por você e fica salvo só no seu PC.
- **Os dados ficam no seu PC**, em `%LOCALAPPDATA%\GameCartridge`: configurações, coleção, contagem de partidas e
  registros de funcionamento.

## Requisitos

- Windows 10 ou 11 de 64 bits.
- Os jogos instalados em uma das lojas compatíveis, ou como executável local.
- Para usar disquetes, um drive real, USB ou virtual que apareça no Windows com uma letra. Para virtual carts, nada
  além do programa.

O .NET já vem incluído na versão para download.

## Como começar

1. Baixe o zip na [página de versões](https://github.com/duhsoares21/game-cartridge-system/releases) e extraia tudo em
   uma pasta.
2. Abra o `GameCartridge.exe` uma vez, para o Windows reconhecer os arquivos `.vcart`.
3. No menu do ícone da área de notificação, abra o **Cartridge Writer**.
4. Preencha os dados do jogo e clique em **SAVE VIRTUAL CART**, ou escolha um drive e clique em **WRITE CARTRIDGE**.
5. Dê dois cliques no arquivo, ou insira o disquete, e aperte **PLAY**.

Os executáveis não são assinados, então o Windows pode mostrar um aviso do SmartScreen na primeira abertura.

## Limitações atuais

- Só funciona no Windows.
- A interface está em inglês.
- Não há instalador nem atualização automática.
- Não há integração com emuladores, conquistas ou capturas de tela.

## Licença

O código é distribuído sob a [licença MIT](../LICENSE). Nomes, logotipos e artes de jogos e lojas pertencem aos seus
donos e não são cobertos por ela.
