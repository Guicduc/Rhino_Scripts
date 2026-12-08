# Smart Search para Grasshopper

Substitui a busca de componentes do Grasshopper (duplo clique no canvas) por uma busca mais inteligente, com favoritos, histórico e aprendizado.

## O que muda

| Busca nativa | Smart Search |
| --- | --- |
| Só acha por nome/apelido exato ou prefixo | Siglas (`dc` → Divide Curve), apelidos CamelCase (`srf split`), erros de digitação (`extrdue`), letras em ordem (`dvcrv`) |
| Só inglês | Também em português: `dividir curva`, `achatar`, `girar`, `deslocar curva` |
| Mesma ordem para todo mundo | Aprende com você: o que você escolhe para cada texto digitado sobe na próxima vez |
| Sem favoritos | Favoritos (`Ctrl+D` ou ⭐), com ordem que você define |
| Sem histórico | Abas **Recentes** e **Mais usados**; busca vazia mostra favoritos + seu histórico |
| Filtros escondidos | `#categoria` filtra: `#vector cross`, `#mesh join` |
| Mostra obsoletos | Esconde obsoletos (opcional no menu) |
| Repete nomes (Rotate de Transform e de Vector, Line componente e parâmetro, cópias de plugins) | Uma linha por nome, com a versão mais provável; as outras ficam no selo `1/2` (`Alt+→` ou clique no selo) |

Também conta os componentes que você arrasta do painel (ribbon), então "Mais usados" reflete o seu uso real.

## Como usar

- **Duplo clique** no canvas vazio → abre o Smart Search.
- **Shift + duplo clique** → abre a busca nativa do Grasshopper.
- **Ctrl+Space** com o canvas em foco → abre o Smart Search na posição do mouse (atalho configurável).
- Menu **Smart Search** na barra do Grasshopper: configurações, apelidos, limpar histórico.

| Tecla | Ação |
| --- | --- |
| `Enter` / clique | Insere o componente |
| `Shift+Enter` / Shift+clique | Insere e mantém aberto (o próximo vai logo abaixo) |
| `↑` `↓` `PgUp` `PgDn` | Navega |
| `Tab` / `Shift+Tab`, `Ctrl+1..4` | Troca de lista: Todos, Favoritos, Recentes, Mais usados (ícones no canto da busca) |
| `Alt+→` `Alt+←` | Alterna entre componentes com o mesmo nome |
| `Ctrl+D` ou clique na ⭐ | Favorita / desfavorita |
| `Alt+↑` `Alt+↓` | Reordena favoritos (na aba Favoritos) |
| `Ctrl+Delete` | Esquece o histórico do item |
| `Ctrl+N` | Abre a busca nativa |
| `Esc` | Fecha |
| Botão direito no item | Menu com as ações acima, outras versões com o mesmo nome, copiar nome/GUID |

Atalhos do Grasshopper (os mesmos da busca nativa; o texto é interpretado pelo próprio Grasshopper):

- `5`, `2.5`, `0<5<10` → Number Slider com valor / intervalo.
- `//texto` ou `"texto"` → Panel com esse texto.
- `1,2,3` → parâmetro Point com esse ponto.
- `+` `-` `*` `/` `\` `%` `&` `<` `>` `=` → componente do operador (Addition, Subtraction...).
- `~` → Scribble; horas como `10:30` → componente de tempo.
- `nome=valor` → busca pelo nome e passa o valor ao componente, ex.: `slider=0<3<9`.

## Visual

Janela compacta (440 px de largura), uma linha por resultado: ícone, nome com a parte digitada em azul, apelido, e categoria à direita. A altura acompanha o número de resultados (até 10 linhas visíveis, depois rola). O rodapé mostra a descrição do item selecionado e quantas vezes você já usou. No Windows 11 a janela tem cantos arredondados.

## Apelidos pessoais

Menu **Smart Search > Editar apelidos** abre `aliases.txt`:

```text
sl = Number Slider
div = Divide Curve | Divide Length
txt = Panel
```

Depois de salvar, use **Smart Search > Recarregar índice e apelidos**.

## Dados

Ficam em `%APPDATA%\Grasshopper\SmartSearch` (menu **Abrir pasta de dados**):

- `usage.tsv`: favoritos, contagem de uso, último uso.
- `queries.tsv`: o que você escolheu para cada texto digitado.
- `settings.ini`: `ReplaceDoubleClick`, `TrackAllInsertions`, `IncludeObsolete`, `Hotkey`, `MaxResults`.
- `aliases.txt`: apelidos pessoais.

## Como funciona o ranking

1. Cada palavra digitada precisa casar com algo: nome, apelido, palavras-chave, tradução pt→en, categoria ou descrição (nessa ordem de peso). Casamento exato > prefixo > contém > erro de digitação.
2. Bônus para nome/apelido exato, sigla, e para componentes nativos comuns (para empates como `slider` → Number Slider, não MD Slider).
3. Componentes com o mesmo nome viram uma linha só. A versão mostrada é a de maior pontuação, preferindo componente nativo a parâmetro (`Params`) e a plugin.
4. Dados pessoais reordenam resultados relevantes, sem puxar resultados ruins: escolha anterior para o mesmo texto (o sinal mais forte), favorito, frequência e recência de uso.

## Compilar, testar e instalar

```powershell
.\test.ps1                 # testes do motor de busca (sem Rhino)
.\build.ps1 -Install       # compila dist\SmartSearch-Rhino7.gha e copia para Components
.\integration-test.ps1     # abre outra instância do Rhino 7 e testa no Grasshopper real
```

`build.ps1 -Install` copia para `C:\Program Files\Rhino 7\Plug-ins\Grasshopper\Components\SmartSearch.gha`. Reinicie o Rhino depois. O teste de integração usa uma pasta de dados temporária e não toca nos seus favoritos.

Para desinstalar, apague `SmartSearch.gha` dessa pasta.
