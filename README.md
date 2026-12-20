<a id="inicio"></a>
<img src="docs/images/victory.svg" width="100%" alt="Victory Launcher — Seu PC. Seu jogo. Seu controle. Windows x64 e .NET 10">

**Victory Launcher** reúne os ajustes do Vodka RDNA em uma janela para Windows. Configure os gráficos com sugestões para o seu PC, proteja seus saves e compare o desempenho entre sessões.

<p align="center">
  <a href="#requisitos-e-compatibilidade">Requisitos</a> ·
  <a href="#primeiros-passos"><strong>Primeiros passos</strong></a> ·
  <a href="#estado-do-projeto">Estado do projeto</a> ·
  <a href="#desenvolvimento">Desenvolvimento</a>
</p>

<p align="center">
  <a href="#gráficos"><img src="docs/images/graficos.svg" width="270" alt="Gráficos — Resolução, FSR e FPS"></a>
  <a href="#cache-e-shaders"><img src="docs/images/cache.svg" width="270" alt="Cache e shaders — Preparo e histórico"></a>
  <a href="#saves-e-backups"><img src="docs/images/saves.svg" width="270" alt="Saves e backups — Verificar e restaurar"></a>
  <a href="#atualizações"><img src="docs/images/atualizacoes.svg" width="270" alt="Atualizações — Git e recuperação"></a>
  <a href="#benchmarks"><img src="docs/images/benchmarks.svg" width="270" alt="Benchmarks — FPS e tempo por quadro"></a>
  <a href="#diagnóstico"><img src="docs/images/diagnostico.svg" width="270" alt="Diagnóstico — Logs e relatórios"></a>
</p>

## Requisitos e compatibilidade

- **Sistema** — Windows x64 com .NET Desktop Runtime 10 para executar a compilação dependente do runtime.
- **Instalação** — arquivos do jogo e uma instalação local confiável do [Vodka RDNA](https://github.com/VGLALALA/vodka-rdna). O launcher usa `--console series-x` internamente.
- **Idiomas** — inglês (padrão), português brasileiro e espanhol. Os passos abaixo usam os nomes dos controles em inglês.

[Baixar Victory Launcher 1.0.0 para Windows x64](https://github.com/DiegoFR20/VictoryLauncher/releases/download/v1.0.0/VictoryLauncher-1.0.0-win-x64.zip) · [Notas da versão e SHA-256](https://github.com/DiegoFR20/VictoryLauncher/releases/tag/v1.0.0)

Consulte as [limitações conhecidas](#estado-do-projeto) antes de atualizar o port. Se você baixou o código-fonte, siga o [guia de compilação](#desenvolvimento).

### Pacote portátil Windows x64

O ZIP autocontido inclui o runtime .NET Desktop. Confira o SHA-256 com `Get-FileHash .\arquivo.zip` e compare com o valor publicado pelo responsável pela distribuição. Extraia **todos** os arquivos em uma pasta gravável e abra `VictoryLauncher.Desktop.exe`. O jogo e o port são instalados separadamente.

Para trocar de versão, feche o launcher e o motor. Guarde a pasta anterior e extraia a nova em outro diretório. Copie `config/settings.json` e a pasta `history` com o aplicativo fechado. Confira o idioma, os ajustes e os caminhos em **Paths** antes de jogar. Se os caminhos apontarem para a pasta antiga, mantenha-a até revisar a configuração. Preserve separadamente os backups em `%LOCALAPPDATA%\VictoryLauncher\Backups` ou no destino personalizado.

O histórico de benchmarks usa `winsqlite3.dll` do Windows. Se a leitura falhar, preserve `history/benchmarks.sqlite` e verifique o diagnóstico antes de tentar uma nova captura.

## Primeiros passos

| Etapa | Onde ir | O que fazer |
| :--- | :--- | :--- |
| **01** | Barra lateral | Escolha o idioma no rodapé. |
| **02** | **Paths** | Selecione as pastas do jogo e do port. Confirme em **Save paths**. |
| **03** | **Overview** | Clique em **Refresh** para conferir os executáveis, as dependências e o espaço livre. |
| **04** | **Graphics** | Escolha a resolução, o limite de FPS e a qualidade de imagem. |
| **05** | **Overview** | Clique em **Play Game** para iniciar o jogo. |

Em **Overview → Quick actions**, abra **Cache & Warm**, **Saves**, **Updates** ou **Benchmarks**. Os atalhos apenas abrem a página escolhida. Em janelas estreitas, aparecem abaixo do cartão de instalação.

> [!TIP]
> Antes de experimentar ajustes, abra **Saves → Create backup**. Use **Verify** para conferir a integridade da cópia.

<details>
<summary><strong>Idiomas, pastas e detecção de hardware</strong></summary>

Escolha o idioma no rodapé da barra lateral. O inglês (en-US) é padrão e fallback. Português brasileiro (pt-BR) e espanhol (es-ES) também estão disponíveis. O launcher mantém as preferências compatíveis e migra idiomas indisponíveis para inglês em config/settings.json. A mudança é imediata. Logs, caminhos, chaves INI e mensagens externas permanecem originais. A roda do mouse percorre 150 unidades por passo padrão, exceto em áreas com rolagem própria.

**Paths** permite escolher as pastas locais do jogo e da raiz do port. Selecione apenas instalações confiáveis. A validação verifica a presença dos executáveis, sem autenticar sua origem. Save paths grava as pastas sem aplicar edições gráficas pendentes. Discard changes restaura as pastas ativas. Enquanto houver edições de caminho, Play e Prepare offline ficam indisponíveis. Os atalhos Open usam as pastas ativas e não criam diretórios. Cache, logs, saves do perfil 7952987A e temporários seguem a estrutura da raiz do port.

**Overview** verifica os executáveis e a presença de três DLLs. Mostra a versão quando disponível nos metadados, espaço livre, cache e duração da última sessão nesta janela. O cartão Hardware lista CPU, RAM instalada, adaptadores de vídeo mapeados pelo Windows, VRAM informada pelo driver e versão do driver do Windows. Refresh atualiza a instalação e o inventário em paralelo. Várias saídas sob o mesmo identificador de vídeo são agrupadas. O inventário não identifica qual GPU o jogo usa. Valores indisponíveis aparecem como Unavailable. Play salva os ajustes de exibição e inicia o jogo sem aplicar o rascunho do INI.

Play e Warm solicitam execução sem janela de console via CreateNoWindow. O motor pode criar janelas próprias.

</details>

## Gráficos

| O que ajustar | Onde editar | Como salvar |
| --- | --- | --- |
| Resolução, limite de FPS, escala FSR e geração de quadros | **Graphics** | **Save display** grava no JSON do launcher |
| Sombras, iluminação, materiais e pós-processamento | **Game graphics** | **Apply to game** confirma a edição do INI e cria um arquivo `.bak` |

Opções `default` recebem sugestões conforme a memória do PC. Cada seletor indica se o valor está salvo no INI, corresponde à sugestão para o PC ou faz parte de um rascunho personalizado. Um valor explícito salvo tem prioridade mesmo quando coincide com a sugestão. Revise antes de aplicar. O motor pode ignorar efeitos experimentais.

> [!IMPORTANT]
> **Play Game** e **Save display** deixam o rascunho do INI pendente. Para aplicar essas alterações, use **Apply to game**.

<details>
<summary><strong>Padrões de vídeo e edição do INI</strong></summary>

**Graphics** permite selecionar resolução, 30 ou 60 FPS, escala FSR e geração de quadros. Reset display recupera 4K, 60 FPS, FSR Quality e geração desligada. Save display grava em `config/settings.json` ao lado do executável. Debug e Release têm configurações separadas. Em caso de JSON inválido, preserve uma cópia e corrija o arquivo antes de reiniciar.

**Overview → Game graphics** abre diretamente o editor, preservando edições pendentes. **Graphics → Game graphics** lê explicitamente `runtime/data/7952987A/settings.ini` pelo botão Load / discard edits. Edita somente chaves reconhecidas e existentes.

O grupo [untested] inclui sombras, iluminação, materiais e efeitos que o motor pode ignorar. Os controles de pós-processamento incluem opções experimentais.

Com uma GPU e pelo menos 16 GiB de RAM e 8 GiB de VRAM, a sugestão de qualidade é alta. Com pelo menos 12 e 4 GiB é média. Nos demais casos é baixa, inclusive com dados insuficientes ou várias GPUs.

A leitura mantém opções explícitas. **Suggest for this PC** refaz o rascunho completo com as sugestões. Apply to game confirma as mudanças e substitui o INI com uma cópia .bak ao lado, preservando comentários e chaves desconhecidas. Se o arquivo mudar após a leitura, recarregue antes de editar. Play e Save display não aplicam o rascunho do INI.

</details>

## Cache e shaders

**Cache & Warm → Prepare offline** inicia a preparação de shaders. O histórico mostra as 20 tentativas mais recentes. Cancelar pode deixar o cache incompleto. Use **Export log** para guardar a saída de uma tentativa.

A preparação pode reduzir o trabalho durante o jogo. Ainda pode haver compilação de shaders na partida. O launcher só calcula o progresso quando o motor fornece contagens explícitas.

<details>
<summary><strong>Como o progresso e o tempo restante são calculados</strong></summary>

**Cache & Warm** usa as escolhas atuais e só inicia a preparação ao clicar em Prepare offline. O padrão é 8 jobs. A interface mantém a saída recente em memória, com limite de tamanho. Só calcula percentuais para contagens explícitas como `PROGRESS 64/27863` ou `pipelines: 40/100`. Sem contagem, aguarda sem estimar a duração. Cancel pode encerrar a árvore de processos à força e deixar o cache incompleto.

O percentual indica a parcela processada. Na validação isolada com quatro jobs, o motor processou 27.863 itens, preparou 25.753 shaders e pulou 2.110. A repetição no mesmo build reutilizou os 25.753 shaders sem novas traduções. O resumo final do motor fica no log. Mesmo após uma preparação completa, o jogo pode processar mais pipelines ao abrir. As contagens das duas etapas são independentes. Aguarde uma cena jogável estável antes de medir o desempenho.

Cada tentativa grava a saída combinada de stdout e stderr em um arquivo .log e o resumo em JSON em `history/warm` junto ao executável. O histórico exibe as 20 tentativas mais recentes entre todas as instalações, com pasta de cache, início, duração, jobs, resultado, código de saída e última contagem disponível. Os arquivos mais antigos continuam em disco. Revise caminhos locais antes de compartilhar. Se o launcher for encerrado abruptamente, o log pode ficar incompleto e sem resumo.

A velocidade média usa a diferença de contagens e o tempo entre a primeira e a última amostra com avanço. O tempo restante divide a quantidade restante na etapa por essa velocidade. São necessários dois avanços em pelo menos cinco segundos. Mudar o total ou regredir a contagem reinicia a medição. A estimativa desaparece após 15 segundos sem avanço ou ao terminar. Esses números descrevem a etapa observada, não o tempo total do processo.

</details>

## Saves e backups

| Ação | Resultado |
| --- | --- |
| **Create backup** | Cria uma cópia nomeada dos saves da instalação ativa |
| **Verify** | Compara os arquivos com o manifesto SHA-256 |
| **Export ZIP** / **Import ZIP** | Transfere backups entre instalações. A importação cria uma entrada no histórico |
| **Restore** | Verifica a cópia escolhida e protege os saves atuais antes da troca |

A meta de retenção indica quantos backups excedem 5, 10, 20 ou 50 cópias por instalação. Zero desativa o aviso. Todas as cópias continuam disponíveis.

> [!NOTE]
> Os backups ficam em `%LOCALAPPDATA%\VictoryLauncher\Backups`. Confira se a unidade está disponível e tem espaço para a cópia de segurança.

<details>
<summary><strong>Integridade, limites do ZIP e recuperação de uma restauração interrompida</strong></summary>

A página verifica arquivos em `runtime/data/7952987A/saves` da instalação ativa. Create backup cria uma pasta em `%LOCALAPPDATA%\VictoryLauncher\Backups`, separada por hash do caminho de origem. O nome informado serve apenas como rótulo. Verify compara a árvore e o SHA-256 de cada arquivo com o manifesto local. Isso detecta corrupção acidental, sem garantir autenticidade contra adulteração do próprio manifesto.

Export ZIP cria um pacote novo, com manifesto e arquivos, fora dos saves e dos backups gerenciados. Import ZIP aceita o formato do Victory, verifica conteúdo e cria uma nova cópia no histórico da instalação ativa. Use Restore separadamente. Limites de 10 mil entradas de dados, manifesto de 4 MiB e 1 GiB descompactado. Use pacotes de origem confiável.

Restore exige confirmação, valida o backup escolhido e cria um backup verificado dos arquivos atuais antes da troca. Uma pasta ausente ou vazia não contém arquivos para copiar. O launcher verifica a cópia preparada, preserva o diretório anterior em `saves.previous-*` e tenta reverter se a troca falhar.

Não inicie o jogo por fora durante a operação. As duas renomeações não são uma transação única. Após interrupção, confira o diretório anterior e as pastas `.staging-*` ou `.pending` antes de iniciar o jogo. Não há limpeza automática. Reserve espaço para as cópias. Links e junções são recusados.

Se a pasta ativa estiver ausente e existirem pastas previous e staging correspondentes, Play e Warm são bloqueados. Saves oferece a recuperação se encontrar o backup de segurança associado. Recuperar exige confirmação e verificação. Esse mecanismo cobre a interrupção entre as renomeações desta versão. Pastas antigas ou sem manifesto correspondente podem exigir recuperação manual.

</details>

## Atualizações

Use **Git** para compilar uma revisão e substituir o executável do port. Use **GitHub / ZIP** para consultar versões e inspecionar pacotes sem instalá-los. Mantenha o jogo fechado durante a atualização.

> [!WARNING]
> Escolha uma fonte de confiança. O build pode baixar dependências e executar código com suas permissões. A pasta separada não é uma sandbox. A confirmação do commit não autentica o autor. A compatibilidade do cache é desconhecida.

### Atualizar pelo Git

1. Em **Atualizações**, cole a URL HTTPS pública do repositório ou clique em **Escolher clone local** e selecione a raiz com a pasta `.git`.
2. Clique em **Verificar e salvar origem**. Confira a origem e o commit. Uma URL consulta o HEAD remoto. Um clone usa o HEAD local sem fazer pull nem incluir edições pendentes.
3. Clique em **Atualizar port** e confira o destino antes de confirmar. Se a revisão mudar, verifique de novo. O launcher baixa a revisão para uma pasta separada e compila com Cargo.
4. Se precisar desfazer a última troca, use **Voltar à versão anterior**. Após interrupção, use **Recuperar atualização** se a página indicar pendência.

<details>
<summary><strong>Ferramentas, arquivos alterados e progresso por etapa</strong></summary>

O fluxo atual espera a estrutura do port suportado, Git, Rust x64 MSVC, ferramentas de C++ x64, Windows SDK e DXC. Confere os manifestos, as DLLs e os shaders reconhecidos, valida o formato PE x64 e substitui apenas `bin/vodka.exe`. Os hashes de referência verificam consistência com a instalação revisada, sem garantir compatibilidade funcional. Reserve espaço para fontes, compilação e backups em `.victory-updates`. Não há limpeza automática. O limite da operação é de 60 minutos. O jogo deve permanecer fechado.

Acompanhe oito etapas na tela. O launcher verifica a instalação, baixa a revisão, valida dependências, compila, confere o executável, verifica o backup, substitui o binário e valida a integridade final. As configurações são preservadas. Se houver interrupção, a lista mostra onde a operação parou e indica a recuperação quando acionada. Cada etapa mostra de 0% a 100%. O Git informa objetos recebidos e o Cargo informa tarefas de compilação. As demais etapas contam verificações e operações concluídas. O percentual não estima tempo restante. Sem contagem disponível, a barra fica animada e a linha mantém o último percentual confirmado. Só a conclusão da etapa libera 100%.

</details>

### Inspeção opcional de ZIP

A Visão geral e Atualizações usam os metadados do executável. Sem versão válida no executável, o launcher verifica o SHA-256 registrado na instalação concluída. Para uma release, usa a tag. Para uma compilação Git, confere a revisão local e a versão declarada nos três manifestos de distribuição do port. Se faltar confirmação, mostra a versão como desconhecida. A detecção é local.

Consulte a versão estável sob demanda. O painel mostra também a versão instalada quando identificável e o último ZIP baixado e conferido na sessão. A transferência temporária exibe percentual, volume e velocidade média.

- **Verificar ZIP local** lê um arquivo que você já possui.
- **Baixar e verificar ZIP** pede confirmação e descarta o arquivo temporário ao concluir, falhar ou cancelar.

O launcher compara o tamanho e o SHA-256 do ZIP com os dados publicados. A correspondência confirma a integridade do arquivo, mas a instalação ainda depende da validação das dependências.

<details>
<summary><strong>Compatibilidade do pacote e recuperação após interrupção</strong></summary>

A inspeção do [pacote v1.4.1](https://github.com/VGLALALA/vodka-rdna/releases/tag/v1.4.1) reconhece 12 entradas e verifica os cabeçalhos de dois executáveis x64 sem executá-los. O fluxo exige um perfil de dependências revisado independentemente do ZIP. A inspeção não comprova compatibilidade funcional nem autoriza a instalação do pacote.

O histórico filtra versões estáveis entre os 30 primeiros registros. Se faltar a versão do executável, informe uma referência manual. As notas intermediárias abrangem apenas as versões carregadas. Releases sem pacote verificável permitem apenas leitura das notas.

Enquanto houver uma atualização pendente, o registro em `.victory-updates` bloqueia operações incompatíveis. **Recuperar atualização** verifica os hashes antes de reverter trocas incompletas ou concluir uma operação confirmada. **Voltar à versão anterior** exige originais verificados. Se a verificação falhar, preserve a pasta de operação para diagnóstico.

</details>

## Benchmarks

1. O pacote publicado inclui o [PresentMon Console 2.6.1 x64](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.1). Em uma compilação local, use **Select PresentMon** se necessário. Escolha um executável confiável.
2. Use **Play Game**, escolha uma cena repetível e volte a **Benchmarks**. Clique em **Capture 30 s**, confirme e retorne ao jogo. Mantenha a mesma câmera, resolução e limite de FPS nas duas medições. O launcher verifica o SHA-256 do console incluído antes de iniciar.
3. Compare sessões no histórico SQLite ou exporte os dados em JSON. Para analisar uma captura anterior, importe um CSV de um único processo com pelo menos 100 quadros válidos.

A página mostra FPS, tempo por quadro, CPU e RAM do processo, uso dos processadores lógicos do sistema e, quando disponíveis, GPU e VRAM pelos contadores do Windows. O 0,1% low exige mil quadros. Eventos do log a até um segundo da queda indicam coincidência temporal. Os possíveis gargalos são hipóteses.

Nos gráficos, a linha contínua mostra FPS ou CPU e a tracejada mostra milissegundos ou GPU. As escalas de FPS e tempo por quadro se ajustam aos dados. Uma lacuna ou um travessão indica ausência de leitura. Zero representa uma medição.

A recomendação exige duas capturas distintas e comparáveis, uma GPU identificada e geração de quadros desligada. Revise a sugestão antes de aplicar. É possível restaurar os ajustes manuais.

## Diagnóstico

**Diagnostics → Export report** gera um relatório com hardware, instalação e logs filtrados. Revise os dados antes de compartilhar, especialmente ao exportar logs brutos.

<details>
<summary><strong>Filtros e privacidade dos relatórios</strong></summary>

A página mostra as últimas 300 mensagens de estado da sessão e lista até 30 arquivos .log de cada origem, em runtime/logs do port ativo e history/warm do launcher. Refresh atualiza a lista e relê o arquivo selecionado. A leitura considera até 256 KiB e 1.500 linhas finais de texto UTF-8. O filtro por nível usa marcadores em inglês e pode não reconhecer formatos diferentes.

Export report cria um TXT novo com hardware, estado da instalação e o trecho filtrado. A prévia e o relatório ocultam caminhos absolutos comuns do Windows, inclusive UNC, até o fim da linha ou aspas. Isso pode ocultar contexto e não remove todos os dados pessoais. Revise antes de compartilhar. O log original e a exportação bruta em Cache & Warm não são alterados.

</details>

## Estado do projeto

As funções principais estão implementadas. As revisões de arquitetura e segurança foram concluídas. A tabela distingue o que já foi testado do que ainda depende de uma instalação real.

| Área | Evidência disponível | Validação pendente |
| --- | --- | --- |
| Saves | Cópias e restaurações em instalações fictícias, com disco cheio simulado e recuperação após interrupção | Compatibilidade entre versões do motor |
| Atualizações | Testes isolados e uma compilação Git real com troca do executável, reversão e conferência dos arquivos por SHA-256 | Compatibilidade do cache entre versões |
| Gráficos | Duas execuções em 4K com 19 ajustes do INI em conjunto, em cópias isoladas da mesma instalação | Efeito individual de cada opção experimental |
| Shaders | Cancelamento, progresso e reutilização de 25.753 shaders confirmados em cópia isolada do mesmo build | Compatibilidade do cache entre builds |
| Interface | Oito páginas em três idiomas, navegação por teclado e transição entre monitores 4K a 150% e Full HD a 100% | Uso com leitor de tela |
| Consumo do launcher | Medição com a janela minimizada antes, durante e após o jogo, com e sem captura | Variação em outros equipamentos |
| Monitoramento | Três capturas reais de 30 s. CPU e RAM das duas primeiras comparadas com amostragem independente | Validação independente de GPU e VRAM |
| Benchmarks | Duas capturas na mesma cena e uma terceira após a sugestão de escala FSR | Repetibilidade do resultado em outras sessões |
| Distribuição | Inicialização local com runtime incluído e leitura do histórico SQLite | Validação em Windows limpo |

### Validação da versão 1.0.0

O ZIP foi testado em uma pasta isolada no Windows x64 de desenvolvimento. O aplicativo carregou o runtime da própria pasta, preservou a configuração e o histórico após reiniciar e as bibliotecas do pacote releram 1.500 quadros sintéticos a 50 FPS. O SHA-256 do arquivo publicado confere com o do ZIP testado. A versão 1.0.0 não foi testada em uma instalação limpa do Windows.

A interface WPF evoluirá aos poucos durante essas etapas, com cartões escuros, destaques em roxo e espaçamento adaptável. A revisão final incluirá navegação por teclado e testes em monitores físicos. A arte desta página ilustra a direção visual do projeto.

## Desenvolvimento

Com o **SDK .NET 10** indicado em [global.json](global.json), execute na raiz do repositório em um terminal PowerShell.

```powershell
dotnet build -c Release
dotnet test -c Release --no-build
dotnet run --project src/VictoryLauncher.Desktop -c Release --no-build
```

A suíte de integração requer Git, Cargo e o compilador Rust com linker para Windows x64. Use uma pasta temporária existente e gravável. Os testes usam arquivos temporários, uma janela WPF em memória e processos auxiliares do Windows. Feche o motor antes dos testes de exclusão mútua, pois o gerenciador verifica processos externos.

<details>
<summary><strong>Publicação, integridade do PresentMon e configuração local</strong></summary>

A primeira publicação com `dotnet publish` baixa o console oficial e verifica o SHA-256. As seguintes reutilizam o arquivo verificado em `obj`. Em caso de falha de integridade, descarte a cópia em `obj/.../PresentMon/2.6.1` e publique novamente. Distribua `PresentMon.exe` e `PresentMon.LICENSE.txt` juntos. Build e testes dispensam esse download.

Para gerar um ZIP portátil, execute na raiz do repositório em Windows x64.

```powershell
dotnet restore src/VictoryLauncher.Desktop -r win-x64 -p:SelfContained=true
.\tools\Package.ps1
```

O script de distribuição recompila em Release, inclui as licenças, verifica o PresentMon e grava um ZIP em `.local` com SHA-256 exibido no terminal. O launcher funciona sem o script. Antes de publicar, revise o conteúdo e teste o mesmo ZIP em Windows limpo sem SDK ou runtime instalado. Abra em inglês, troque o idioma, salve ajustes fictícios, reinicie e confira a persistência. Importe um CSV sintético, confira o histórico após reiniciar e repita com uma configuração preexistente. Registre o hash, a versão do Windows e os resultados.

Trabalhe na main e ative as verificações locais com `git config core.hooksPath .githooks`. Antes de publicar, revise o diff, compile em Release e execute os testes.

Por padrão, as pastas `game` e `engine` ficam junto ao executável. A opção `-p:VictoryLocalInstall=true` permite personalizar o título, o ícone e os diretórios. Mantenha os arquivos de personalização fora do Git.

</details>

### Arquitetura

O launcher usa C# e .NET 10, com WPF, MVVM e CommunityToolkit.Mvvm na interface. A suíte de testes usa xUnit.

| Projeto | Responsabilidade |
| --- | --- |
| [Domain](src/VictoryLauncher.Domain) | Modelos e validação das configurações |
| [Application](src/VictoryLauncher.Application) | Contratos, comparação de versões e estimativas de progresso |
| [Infrastructure](src/VictoryLauncher.Infrastructure) | Arquivos, processos, hardware e integração com o motor |
| [Desktop](src/VictoryLauncher.Desktop) | Interface WPF, traduções e ViewModels |

<details>
<summary><strong>Processos e limites da integração</strong></summary>

Os comandos seguem os scripts locais environment.ps1, play.ps1 e prepare.ps1 como referência, sem executá-los. O processo filho usa bin como diretório de trabalho e recebe um ambiente próprio. O bloqueio nomeado coordena instâncias do launcher na mesma sessão do Windows. Scripts externos podem iniciar depois da verificação de processos.

As escalas alternativas e a geração de quadros permanecem experimentais. A presença das DLLs não comprova compatibilidade.

</details>

<p align="center"><a href="#inicio">↑ Voltar ao início</a></p>
