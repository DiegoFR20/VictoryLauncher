<a id="inicio"></a>
<img src="docs/images/victory.png" width="100%" alt="Victory Launcher — um trem cruza as montanhas rumo à cidade ao pôr do sol">

<div align="center">

### Seu jogo no PC, do primeiro ajuste ao próximo save.

**Victory Launcher** reúne configurações gráficas, preparação de shaders, gerenciamento de saves, atualizações do port, benchmarks e diagnóstico de desempenho em uma única interface para Windows.

Projetado para a integração com o Vodka RDNA, com ajustes orientados pelo hardware do PC e controle explícito sobre operações que alteram a instalação.

`Windows x64` &nbsp; `.NET 10` &nbsp; `WPF` &nbsp; `3 idiomas`

[Começar](#primeiros-passos) · [Gráficos](#gráficos) · [Saves](#saves) · [Cache e diagnóstico](#cache-e-diagnóstico) · [Atualizações](#atualizações) · [Benchmarks](#benchmarks) · [Desenvolvimento](#desenvolvimento) · [Estado do projeto](#estado-do-projeto)

</div>

---

## Primeiros passos

Tenha à mão os arquivos do jogo e uma instalação local do Vodka RDNA. Para executar o launcher, use o **.NET Desktop Runtime 10** para Windows x64. Se você baixou o código-fonte, comece pelo [guia de compilação](#desenvolvimento).

<details>
<summary><strong>Compatibilidade atual e requisitos do port</strong></summary>

A integração disponível hoje é o [Vodka RDNA](https://github.com/VGLALALA/vodka-rdna). O launcher usa `--console series-x` internamente.

A inspeção do [pacote v1.4.1](https://github.com/VGLALALA/vodka-rdna/releases/tag/v1.4.1) reconhece 12 entradas e verifica os cabeçalhos de dois executáveis x64 sem executá-los. O fluxo exige um perfil de dependências revisado independentemente do ZIP. A inspeção não comprova compatibilidade funcional nem autoriza a instalação do pacote.

</details>

| Etapa | Onde ir | O que fazer |
| :--- | :--- | :--- |
| **01** | Barra lateral | Escolha o idioma no rodapé. |
| **02** | **Paths** | Selecione as pastas do jogo e do port. Confirme em **Save paths**. |
| **03** | **Overview** | Clique em **Refresh** para conferir os executáveis, as dependências e o espaço livre. |
| **04** | **Graphics** | Escolha a resolução, o limite de FPS e a qualidade de imagem. |
| **05** | **Overview** | Clique em **Play** para iniciar o jogo. |

> [!TIP]
> Antes de experimentar ajustes, abra **Saves → Create backup**. Use **Verify** para conferir a integridade da cópia.

<details>
<summary><strong>Idiomas, pastas e detecção de hardware</strong></summary>

Escolha o idioma no rodapé da barra lateral. O inglês (en-US) é padrão e fallback. Português brasileiro (pt-BR) e espanhol (es-ES) também estão disponíveis. O launcher mantém as preferências compatíveis e migra idiomas indisponíveis para inglês em config/settings.json. A mudança é imediata. A redução para `en-US` e `pt-BR` está planejada para a etapa final de interface. Logs, caminhos, chaves INI e mensagens externas permanecem originais. A roda do mouse percorre 150 unidades por passo padrão, exceto em áreas com rolagem própria.

**Paths** permite escolher as pastas locais do jogo e da raiz do port. Selecione apenas instalações confiáveis. A validação verifica a presença dos executáveis, sem autenticar sua origem. Save paths grava as pastas sem aplicar edições gráficas pendentes. Discard changes restaura as pastas ativas. Enquanto houver edições de caminho, Play e Prepare offline ficam indisponíveis. Os atalhos Open usam as pastas ativas e não criam diretórios. Cache, logs, saves do perfil 7952987A e temporários seguem a estrutura da raiz do port.

**Overview** verifica os executáveis e a presença de três DLLs. Mostra a versão quando disponível nos metadados, espaço livre, cache e duração da última sessão nesta janela. O cartão Hardware lista CPU, RAM instalada, adaptadores de vídeo mapeados pelo Windows, VRAM informada pelo driver e versão do driver do Windows. Refresh atualiza a instalação e o inventário em paralelo. Várias saídas sob o mesmo identificador de vídeo são agrupadas. O inventário não identifica qual GPU o jogo usa. Valores indisponíveis aparecem como Unavailable. Play salva os ajustes e inicia o jogo.

Play e Warm solicitam execução sem janela de console via CreateNoWindow. O motor pode criar janelas próprias.

</details>

## Gráficos

Há dois lugares para salvar alterações. Escolha conforme o que você quer ajustar.

| O que ajustar | Onde editar | Como salvar |
| --- | --- | --- |
| Resolução, limite de FPS, escala FSR e geração de quadros | **Graphics** | **Save display** grava no JSON do launcher |
| Sombras, iluminação, materiais e pós-processamento | **Game graphics** | **Apply to game** confirma a edição do INI e cria um arquivo `.bak` |

Opções `default` recebem sugestões conforme a memória do PC. Revise o rascunho antes de aplicar. Algumas opções gráficas são experimentais. O motor pode ignorá-las.

> [!IMPORTANT]
> **Play** e **Save display** deixam o rascunho do INI pendente. Para aplicar essas alterações, use **Apply to game**.

<details>
<summary><strong>Padrões de vídeo e edição do INI</strong></summary>

**Graphics** permite selecionar resolução, 30 ou 60 FPS, escala FSR e geração de quadros. Reset display recupera 4K, 60 FPS, FSR Quality e geração desligada. Save display grava em `config/settings.json` ao lado do executável. Debug e Release têm configurações separadas. Em caso de JSON inválido, preserve uma cópia e corrija o arquivo antes de reiniciar.

**Overview → Game graphics** abre diretamente o editor, preservando edições pendentes. **Graphics → Game graphics** lê explicitamente `runtime/data/7952987A/settings.ini` pelo botão Load / discard edits. Edita somente chaves reconhecidas e existentes. O grupo [untested] inclui sombras, iluminação, materiais e efeitos que o motor pode ignorar. Os controles de pós-processamento incluem opções experimentais. Com uma GPU e pelo menos 16 GiB de RAM e 8 GiB de VRAM, a sugestão de qualidade é alta. Com pelo menos 12 e 4 GiB é média. Nos demais casos é baixa, inclusive com dados insuficientes ou várias GPUs. A leitura mantém opções explícitas. **Suggest for this PC** refaz o rascunho completo com as sugestões. Apply to game confirma as mudanças e substitui o INI com uma cópia .bak ao lado, preservando comentários e chaves desconhecidas. Se o arquivo mudar após a leitura, recarregue antes de editar. Play e Save display não aplicam o rascunho do INI.

</details>

## Saves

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

Restore exige confirmação, valida o backup escolhido e cria um backup verificado dos arquivos atuais antes da troca. Uma pasta ausente ou vazia não contém arquivos para copiar. O launcher verifica a cópia preparada, preserva o diretório anterior em `saves.previous-*` e tenta reverter se a troca falhar. Não inicie o jogo por fora durante a operação. As duas renomeações não são uma transação única. Após interrupção, confira o diretório anterior e as pastas .staging-* ou .pending antes de iniciar o jogo. Não há limpeza automática. Reserve espaço para as cópias. Links e junções são recusados.

Se a pasta ativa estiver ausente e existirem pastas previous e staging correspondentes, Play e Warm são bloqueados. Saves oferece a recuperação se encontrar o backup de segurança associado. Recuperar exige confirmação e verificação. Esse mecanismo cobre a interrupção entre as renomeações desta versão. Pastas antigas ou sem manifesto correspondente podem exigir recuperação manual.

</details>

## Cache e diagnóstico

- **Cache & Warm → Prepare offline** inicia a preparação de shaders. O histórico mostra as 20 tentativas mais recentes. Cancelar pode deixar o cache incompleto.
- **Diagnostics → Export report** gera um relatório com hardware, instalação e logs filtrados. Revise os dados antes de compartilhar, especialmente ao exportar logs brutos.

<details>
<summary><strong>Como o progresso e o tempo restante são calculados</strong></summary>

**Cache & Warm** usa as escolhas atuais e só inicia a preparação ao clicar em Prepare offline. O padrão é 8 jobs. A interface mantém a saída recente em memória, com limite de tamanho. Só calcula percentuais para contagens explícitas como `pipelines: 40/100`. O formato real ainda precisa de validação. A preparação não elimina necessariamente a compilação em jogo. Cancel pode encerrar a árvore de processos à força e deixar o cache incompleto.

Cada tentativa grava a saída combinada de stdout e stderr em um arquivo .log e o resumo em JSON em `history/warm` junto ao executável. O histórico exibe as 20 tentativas mais recentes entre todas as instalações, com pasta de cache, início, duração, jobs, resultado, código de saída e última contagem disponível. Os arquivos mais antigos continuam em disco. Use **Export log** para copiar o log de uma tentativa para um arquivo novo. Revise caminhos locais antes de compartilhar. Se o launcher for encerrado abruptamente, o log pode ficar incompleto e sem resumo.

A velocidade média usa a diferença de contagens e o tempo entre a primeira e a última amostra com avanço. O tempo restante divide os pipelines pendentes por essa velocidade. São necessários dois avanços em pelo menos cinco segundos. Mudar o total ou regredir a contagem reinicia a medição. A estimativa desaparece após 15 segundos sem avanço ou ao terminar. Esses números descrevem a etapa observada, não o tempo total do processo.

</details>

<details>
<summary><strong>Filtros e privacidade dos relatórios</strong></summary>

A página mostra as últimas 300 mensagens de estado da sessão e lista até 30 arquivos .log de cada origem, em runtime/logs do port ativo e history/warm do launcher. Refresh atualiza a lista e relê o arquivo selecionado. A leitura considera até 256 KiB e 1.500 linhas finais de texto UTF-8. O filtro por nível usa marcadores em inglês e pode não reconhecer formatos diferentes.

Export report cria um TXT novo com hardware, estado da instalação e o trecho filtrado. A prévia e o relatório ocultam caminhos absolutos comuns do Windows, inclusive UNC, até o fim da linha ou aspas. Isso pode ocultar contexto e não remove todos os dados pessoais. Revise antes de compartilhar. O log original e a exportação bruta em Cache & Warm não são alterados.

</details>

## Atualizações

Consulte a versão estável sob demanda. O painel mostra também a versão instalada quando identificável e o último ZIP baixado e conferido na sessão. A transferência temporária exibe percentual, volume e velocidade média. Ao atualizar pelo Git, acompanhe oito etapas na tela. O launcher verifica a instalação, baixa a revisão, valida dependências, compila, confere o executável, verifica o backup, substitui o binário e valida a integridade final. As configurações são preservadas. Se houver interrupção, a lista mostra onde a operação parou e indica a recuperação quando acionada. Cada etapa mostra de 0% a 100%. O Git informa objetos recebidos e o Cargo informa tarefas de compilação. As demais etapas contam verificações e operações concluídas. O percentual não estima tempo restante. Sem contagem disponível, a barra fica animada e a linha mantém o último percentual confirmado. Só a conclusão da etapa libera 100%. O launcher não autentica o autor do commit. Revise a origem antes de compilar.

### Atualizar pelo Git

1. Em **Atualizações**, cole a URL HTTPS pública do repositório ou clique em **Escolher clone local** e selecione a raiz com a pasta `.git`.
2. Clique em **Verificar e salvar origem**. Confira a origem e o commit. Uma URL consulta o HEAD remoto. Um clone usa o HEAD local sem fazer pull nem incluir edições pendentes.
3. Clique em **Atualizar port** e confira o destino antes de confirmar. Se a revisão mudar, verifique de novo. O launcher baixa a revisão para uma pasta separada e compila com Cargo.
4. Se precisar desfazer a última troca, use **Voltar à versão anterior**. Após interrupção, use **Recuperar atualização** se a página indicar pendência.

> [!WARNING]
> Escolha uma fonte de confiança. O build pode baixar dependências e executar código com suas permissões. A pasta separada não é uma sandbox. A confirmação do commit não autentica o autor. A compatibilidade do cache é desconhecida.

O fluxo atual espera a estrutura do port suportado, Git, Rust x64 MSVC, ferramentas de C++ x64, Windows SDK e DXC. Confere os manifestos, as DLLs e os shaders reconhecidos, valida o formato PE x64 e substitui apenas `bin/vodka.exe`. Os hashes de referência verificam consistência com a instalação revisada, sem garantir compatibilidade funcional. Reserve espaço para fontes, compilação e backups em `.victory-updates`. Não há limpeza automática. O limite da operação é de 60 minutos. O jogo deve permanecer fechado.

### Inspeção opcional de ZIP

A seção **GitHub / ZIP** serve apenas para comparar versões e inspecionar pacotes. O fluxo Git dispensa ZIP.

- **Verificar ZIP local** lê um arquivo que você já possui.
- **Baixar e verificar ZIP** pede confirmação e descarta o arquivo temporário ao concluir, falhar ou cancelar.

O launcher compara o tamanho e o SHA-256 do ZIP com os dados publicados. A correspondência confirma a integridade do arquivo, mas a instalação ainda depende da validação das dependências.

<details>
<summary><strong>Comparação de versões e recuperação</strong></summary>

O histórico filtra versões estáveis entre os 30 primeiros registros. Se faltar a versão do executável, informe uma referência manual. As notas intermediárias abrangem apenas as versões carregadas. Releases sem pacote verificável permitem apenas leitura das notas.

O mecanismo foi exercitado com repositórios Git temporários, programa Rust mínimo e ZIPs fictícios. A consulta e o download simulados, a instalação fictícia e o rollback com preservação de alterações posteriores foram validados. A atualização real do motor permanece pendente de validação autorizada. O journal em `.victory-updates` bloqueia operações incompatíveis enquanto houver atualização pendente. Recuperar atualização verifica os hashes antes de reverter trocas incompletas ou concluir uma operação confirmada. Voltar à versão anterior exige originais verificados. Se a verificação falhar, preserve a pasta de operação para diagnóstico.

</details>

## Benchmarks

O launcher já inclui e seleciona o [PresentMon Console 2.6.1 x64](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.1). A captura pede confirmação. O console incluído tem o SHA-256 conferido antes de iniciar. Se escolher outro arquivo, verifique sua procedência. Se necessário, use **Select PresentMon** para escolher outro executável confiável. Inicie o jogo pelo launcher e capture 30 segundos em uma cena repetível. Para analisar uma captura anterior, importe um CSV de um único processo com ao menos 100 quadros válidos.

A página mostra FPS, tempo por quadro, CPU e RAM do processo, uso dos processadores lógicos do sistema e, quando disponíveis, GPU e VRAM pelos contadores do Windows. O 0,1% low exige mil quadros. Eventos do log próximos às quedas indicam coincidência temporal. Os possíveis gargalos são hipóteses.

Compare sessões no histórico SQLite local ou exporte JSON. A recomendação exige duas capturas comparáveis, uma GPU identificada e geração de quadros desligada. Revise a sugestão antes de aplicar. É possível restaurar os ajustes manuais.

A disponibilidade do PresentMon e a leitura dos sensores foram verificadas no Windows com o compositor da área de trabalho. O armazenamento SQLite, a comparação e a exportação JSON foram validados com medições sintéticas. A precisão das capturas em jogo, as correlações e as recomendações ainda precisam de validação real.

## Desenvolvimento

A primeira publicação com `dotnet publish` baixa o console oficial e verifica o SHA-256. As seguintes reutilizam o arquivo verificado em `obj`. Em caso de falha de integridade, descarte a cópia em `obj/.../PresentMon/2.6.1` e publique novamente. Distribua `PresentMon.exe` e `PresentMon.LICENSE.txt` juntos. Build e testes dispensam esse download.

Trabalhe na main e ative as verificações locais com `git config core.hooksPath .githooks`. Antes de publicar, revise o diff, compile em Release e execute os testes.

Por padrão, as pastas game e engine ficam junto ao executável. Para uma publicação personalizada, use `-p:VictoryLocalInstall=true` com os arquivos privados .local/launcher.ico e .local/launch.json. O JSON aceita Title e caminhos absolutos GameDirectory, EngineDirectory e BackupDirectory. Mantenha esses arquivos fora do Git.

Com o **SDK .NET 10** indicado em [global.json](global.json), execute na raiz do repositório em um terminal PowerShell.

```powershell
dotnet build -c Release
dotnet test -c Release --no-build
dotnet run --project src/VictoryLauncher.Desktop -c Release --no-build
```

A suíte de integração requer Git, Cargo e o compilador Rust com linker para Windows x64. Use uma pasta temporária existente e gravável. Os testes usam arquivos temporários, uma janela WPF em memória e processos auxiliares do Windows. Feche o motor antes dos testes de exclusão mútua, pois o gerenciador verifica processos externos.

### Arquitetura

| Projeto | Responsabilidade |
| --- | --- |
| [Domain](src/VictoryLauncher.Domain) | Modelos e validação das configurações |
| [Application](src/VictoryLauncher.Application) | Contratos, comparação de versões e estimativas de progresso |
| [Infrastructure](src/VictoryLauncher.Infrastructure) | Arquivos, processos, hardware e integração com o motor |
| [Desktop](src/VictoryLauncher.Desktop) | Interface WPF, traduções e ViewModels |

<details>
<summary><strong>Processos e limites da integração</strong></summary>

Os comandos seguem os scripts locais environment.ps1, play.ps1 e prepare.ps1 como referência, sem executá-los. O processo filho usa bin como diretório de trabalho e recebe um ambiente próprio. O bloqueio nomeado coordena instâncias do launcher na mesma sessão do Windows. Scripts externos podem iniciar depois da verificação de processos.

O perfil informado como validado é o padrão. Outras escalas e geração de quadros permanecem experimentais. A presença das DLLs não comprova compatibilidade. A precisão das métricas e a atualização ainda precisam de validação em jogo e instalação reais. Esta versão não publica nem modifica automaticamente a instalação.

</details>

## Estado do projeto

O Victory Launcher está em desenvolvimento, na etapa de validação e preparação para a versão 1.0.0. A implementação das funcionalidades principais, a auditoria arquitetural e a revisão de segurança foram concluídas. Isso não significa que todas as operações tenham sido homologadas em uma instalação real.

| Área | Estado |
| --- | --- |
| Arquitetura, segurança e integridade | Revisões concluídas |
| Backups, atualizações e rollback | Validados em instalações fictícias |
| PresentMon, sensores e persistência | Disponibilidade verificada no Windows e persistência validada com medições sintéticas |
| Resiliência e recuperação | Validação complementar pendente |
| Motor, gráficos, shaders e caches | Validação real pendente |
| Benchmarks e diagnóstico em jogo | Validação real pendente |
| Distribuição e versão 1.0.0 | Homologação pendente |

### Evolução da interface

A interface WPF será modernizada progressivamente durante as próximas etapas, com tema escuro, destaques em roxo, hierarquia visual mais clara e melhor aproveitamento do espaço. O planejamento inclui estilos compartilhados, tipografia, navegação, cards, indicadores de progresso e gráficos de desempenho.

A evolução preservará as funcionalidades existentes, a arquitetura MVVM e a compatibilidade com diferentes resoluções, escalas de DPI e idiomas. Não está prevista migração de tecnologia, inclusão de bibliotecas visuais pesadas ou ampliação do escopo funcional. Os refinamentos serão avaliados também pelo impacto no consumo de recursos. A harmonização final incluirá acessibilidade, navegação por teclado e validação em monitores físicos.

### Próximos passos

1. Complementar os testes de resiliência e recuperação, reutilizando evidências existentes.
2. Validar a atualização real do RDNA, as configurações gráficas e a preparação de shaders e caches.
3. Validar capturas em jogo, diagnósticos e recomendações de desempenho.
4. Medir o consumo do launcher e corrigir somente gargalos comprovados.
5. Harmonizar a interface, revisar traduções e acessibilidade e reduzir os idiomas para en-US e pt-BR.
6. Validar o pacote portátil Windows x64 com runtime incluído em ambiente limpo, concluir a documentação e homologar a versão 1.0.0.

As validações reais são distintas dos testes automatizados e exigem autorização específica durante o desenvolvimento. Após a publicação da versão 1.0.0, o foco será manutenção, correções de bugs, segurança e compatibilidade com o Vodka RDNA.

<img src="docs/images/horizon.png" width="100%" alt="Uma mesa de PC diante da cidade iluminada e da linha de trem ao anoitecer">

<p align="center"><a href="#inicio">↑ Voltar ao início</a></p>
