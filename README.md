# Victory Launcher

Launcher WPF multilíngue para Windows x64 e Vodka RDNA. Requer SDK .NET 10 para desenvolvimento. A execução local depende do Windows Desktop Runtime 10.

## Configuração do PC

O launcher usa internamente --console series-x para iniciar o motor. A configuração automática conforme o hardware do PC está planejada, sem seleção de console.

Hoje o launcher suporta apenas o RDNA. Está previsto o suporte a outros ports, com consulta à documentação da versão escolhida, verificação de requisitos e dependências e configuração automática após confirmação.

## Desenvolvimento

Execute `dotnet build -c Release` e `dotnet test -c Release --no-build` na raiz do repositório.

Use uma pasta temporária existente e gravável. Os testes usam arquivos temporários, uma janela WPF em memória e processos auxiliares do Windows. Feche o RDNA antes dos testes de exclusão mútua, pois o gerenciador verifica processos externos.

## Uso

Escolha o idioma no rodapé da barra lateral. A lista mostra os nomes nativos em inglês (padrão), português brasileiro, espanhol, italiano, francês, alemão, chinês simplificado e russo. A mudança é imediata e salva em `config/settings.json`. Não altera idioma do jogo, chaves INI ou logs. Algumas mensagens técnicas e dinâmicas podem permanecer em inglês. A roda do mouse percorre 150 unidades por passo padrão, exceto em áreas com rolagem própria.

- **Overview** verifica os executáveis e a presença de três DLLs. Mostra a versão quando disponível nos metadados, espaço livre, cache e duração da última sessão nesta janela. O cartão Hardware lista CPU, RAM instalada, adaptadores de vídeo mapeados pelo Windows, VRAM informada pelo driver e versão do driver do Windows. Refresh atualiza a instalação e o inventário em paralelo. Várias saídas sob o mesmo identificador de vídeo são agrupadas. O inventário não identifica qual GPU o jogo usa. Valores indisponíveis aparecem como Unavailable. Play salva os ajustes e inicia o jogo.
- **Graphics** permite selecionar resolução, 30 ou 60 FPS, escala FSR e geração de quadros. Reset display recupera 4K, 60 FPS, FSR Quality e geração desligada. Save display grava em `config/settings.json` ao lado do executável. Debug e Release têm configurações separadas. Em caso de JSON inválido, preserve uma cópia e corrija o arquivo antes de reiniciar.
- **Overview → Game graphics** abre diretamente o editor, preservando edições pendentes. **Graphics → Game graphics** lê explicitamente `runtime/data/7952987A/settings.ini` pelo botão Load / discard edits. Edita somente chaves reconhecidas e existentes. O grupo [untested] inclui sombras, iluminação, materiais e efeitos que o motor pode ignorar. Os controles de pós-processamento incluem opções experimentais. Automático do jogo (Automatic (game)) representa `default` no INI quando o valor efetivo é desconhecido. Apply to game confirma as mudanças e substitui o INI com uma cópia .bak ao lado, preservando comentários e chaves desconhecidas. Se o arquivo mudar após a leitura, recarregue antes de editar. Play e Save display não aplicam o rascunho do INI.
- **Paths** permite escolher as pastas locais do jogo e da raiz RDNA. Selecione apenas instalações confiáveis. A validação verifica a presença dos executáveis, sem autenticar sua origem. Save paths grava as pastas sem aplicar edições gráficas pendentes. Discard changes restaura as pastas ativas. Enquanto houver edições de caminho, Play e Prepare offline ficam indisponíveis. Os atalhos Open usam as pastas ativas e não criam diretórios. Cache, logs, saves do perfil 7952987A e temporários seguem a estrutura da raiz RDNA.
- **Cache & Warm** usa as escolhas atuais e só inicia a preparação ao clicar em Prepare offline. O padrão é 8 jobs. A interface mantém a saída recente em memória, com limite de tamanho. Só calcula percentuais para contagens explícitas como `pipelines: 40/100`. O formato real ainda precisa de validação. A preparação não elimina necessariamente a compilação em jogo. Cancel pode encerrar a árvore de processos à força e deixar o cache incompleto.

## Saves

A meta de retenção indica quantos backups excedem 5, 10, 20 ou 50 cópias por instalação. Zero desativa o aviso. Todas as cópias continuam disponíveis.

A página verifica arquivos em `runtime/data/7952987A/saves` da instalação ativa. Create backup cria uma pasta em `G:\Victory\Backups\VictoryLauncher`, separada por hash do caminho de origem. O nome informado serve apenas como rótulo. Verify compara a árvore e o SHA-256 de cada arquivo com o manifesto local. Isso detecta corrupção acidental, sem garantir autenticidade contra adulteração do próprio manifesto.

Restore exige confirmação, valida o backup escolhido e cria um backup verificado dos arquivos atuais antes da troca. Uma pasta ausente ou vazia não contém arquivos para copiar. O launcher verifica a cópia preparada, preserva o diretório anterior em `saves.previous-*` e tenta reverter se a troca falhar. Não inicie o jogo por fora durante a operação. As duas renomeações não são uma transação única. Após interrupção, confira o diretório anterior e as pastas .staging-* ou .pending antes de iniciar o jogo. Não há limpeza automática. Reserve espaço para as cópias. Links e junções são recusados.

## Diagnostics

A página mostra as últimas 300 mensagens de estado da sessão e lista até 30 arquivos .log de cada origem, em runtime/logs do RDNA ativo e history/warm do launcher. Refresh atualiza a lista e relê o arquivo selecionado. A leitura considera até 256 KiB e 1.500 linhas finais de texto UTF-8. O filtro por nível usa marcadores em inglês e pode não reconhecer formatos diferentes.

Export report cria um TXT novo com hardware, estado da instalação e o trecho filtrado. A prévia e o relatório ocultam caminhos absolutos comuns do Windows, inclusive UNC, até o fim da linha ou aspas. Isso pode ocultar contexto e não remove todos os dados pessoais. Revise antes de compartilhar. O log original e a exportação bruta em Cache & Warm não são alterados.

Export ZIP cria um pacote novo, com manifesto e arquivos, fora dos saves e dos backups gerenciados. Import ZIP aceita o formato do Victory, verifica conteúdo e cria uma nova cópia no histórico da instalação ativa. Use Restore separadamente. Limites de 10 mil entradas de dados, manifesto de 4 MiB e 1 GiB descompactado. Use pacotes de origem confiável.

Se a pasta ativa estiver ausente e existirem pastas previous e staging correspondentes, Play e Warm são bloqueados. Saves oferece a recuperação se encontrar o backup de segurança associado. Recuperar exige confirmação e verificação. Esse mecanismo cobre a interrupção entre as renomeações desta versão. Pastas antigas ou sem manifesto correspondente podem exigir recuperação manual.

## Histórico de preparação

Cada tentativa grava a saída combinada de stdout e stderr em um arquivo .log e o resumo em JSON em `history/warm` junto ao executável. O histórico exibe as 20 tentativas mais recentes entre todas as instalações, com pasta de cache, início, duração, jobs, resultado, código de saída e última contagem disponível. Os arquivos mais antigos continuam em disco. Use **Export log** para copiar o log de uma tentativa para um arquivo novo. Revise caminhos locais antes de compartilhar. Se o launcher for encerrado abruptamente, o log pode ficar incompleto e sem resumo.

A velocidade média usa a diferença de contagens e o tempo entre a primeira e a última amostra com avanço. O tempo restante divide os pipelines pendentes por essa velocidade. São necessários dois avanços em pelo menos cinco segundos. Mudar o total ou regredir a contagem reinicia a medição. A estimativa desaparece após 15 segundos sem avanço ou ao terminar. Esses números descrevem a etapa observada, não o tempo total do processo.

## Atualizações do motor

O histórico filtra versões estáveis entre os 30 primeiros registros. Se faltar a versão do executável, informe uma referência manual. As notas intermediárias abrangem apenas as versões carregadas. Releases sem pacote verificável permitem apenas leitura das notas.

Updates consulta a [release estável do repositório de referência](https://github.com/VGLALALA/vodka-rdna/releases) quando solicitado. Mostra notas, versão, tamanho e SHA-256 disponível. A instalação de versões reais está desativada. Compatibilidade do cache desconhecida. Nenhum cache é apagado.

Use **Baixar e verificar ZIP** para confirmar um download temporário. O arquivo é descartado após inspeção, falha ou cancelamento. A versão v1.4.1 tem 12 entradas, incluindo dois executáveis x64 e scripts que o launcher não executa. As dependências externas continuam sem aprovação. Para usar um arquivo existente, escolha **Verificar ZIP local**. A leitura confere tamanho e SHA-256 com a versão consultada. Para a estrutura plana reconhecida, verifica também os cabeçalhos PE x64 sem executar nem extrair os arquivos na instalação. Estruturas desconhecidas são recusadas. A [documentação do RDNA](https://github.com/VGLALALA/vodka-rdna) descreve componentes distribuídos separadamente. A aprovação exige ainda um perfil independente de hashes por versão. Por enquanto existem apenas perfis de teste.

O mecanismo foi exercitado com ZIPs fictícios e streams locais. O journal em .victory-updates bloqueia operações incompatíveis enquanto houver atualização pendente. Recuperar atualização verifica os hashes antes de reverter trocas incompletas ou concluir uma operação confirmada. Voltar à versão anterior exige originais verificados. Se a verificação falhar, preserve a pasta de operação para diagnóstico.

Play e Warm solicitam execução sem janela de console via CreateNoWindow. O motor pode criar janelas próprias.

## Arquitetura e limites

Domain valida as configurações. Application define contratos e interpreta contagens. Infrastructure consulta a instalação, substitui o JSON via arquivo temporário e monta os comandos com ArgumentList. Desktop injeta os serviços na janela e usa MVVM e Theme.xaml.

Os comandos seguem os scripts locais environment.ps1, play.ps1 e prepare.ps1 como referência, sem executá-los. O processo filho usa bin como diretório de trabalho e recebe um ambiente próprio. O bloqueio nomeado coordena instâncias do launcher na mesma sessão do Windows. Scripts externos podem iniciar depois da verificação de processos.

O perfil informado como validado é o padrão. Outras escalas e geração de quadros permanecem experimentais. A presença das DLLs não comprova compatibilidade. Ainda faltam identificação confiável do build, atualização real e benchmarks. Esta versão não publica nem modifica automaticamente a instalação.
