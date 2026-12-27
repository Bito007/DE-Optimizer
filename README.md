# DE Optimizer

Eu tinha vários programas de otimização instalados no meu computador, e cada um fazia uma coisa diferente: um limpava arquivos, outro liberava memória, outro ajustava o desempenho, outro mexia nos serviços. O DE Optimizer nasceu da vontade de juntar tudo isso em um único programa.

Além disso, muitas otimizações do Windows existem, mas dão trabalho: é preciso procurar a opção certa no registro, nos serviços, nas configurações de energia ou em ferramentas escondidas, e isso leva tempo. O DE Optimizer deixa esse caminho mais fácil e mais rápido: você escolhe um preset, vê o que está ativo no seu PC e aplica (ou desfaz) cada ajuste em poucos cliques.

> Criado por **Dias Experience**.

## Recursos

- **Presets de intensidade:** Muito baixo, Baixo, Médio, Alto e Muito alto (= padrão do Windows). O app recomenda um preset de acordo com a RAM e os núcleos do seu PC.
- **~58 otimizações**, todas com detecção do estado atual e reversão.
- **Conferir otimizações:** verificação item por item, com relatório em `.txt`.
- **Modo Jogo:** prioridades de processo, overlay de FPS/CPU/RAM/GPU e lista "Meus jogos" com turbo automático.
- **Resolução automática por jogo.**
- **Segundo plano:** mostra os programas abertos sem janela, explica o que são e permite encerrar ou bloquear os que você não usa. O bloqueio tira o programa da inicialização e o encerra se ele voltar escondido. O Windows e o antivírus ficam protegidos, e tudo pode ser desbloqueado.
- **Teste de internet:** ping, perda de pacotes e comparação de servidores de DNS. O app não troca o DNS, só mostra como fazer.
- **Saúde do PC:** aviso de falha no SSD/HD, alerta de calor e aviso de driver de vídeo antigo com link para o site oficial.
- **Drivers:** procura drivers novos pelo Windows Update uma vez por semana e só instala os que você confirmar, com ponto de restauração antes. A BIOS não é instalada pelo app.
- **Assistente de primeiro uso:** três perguntas para sugerir o nível ideal.
- **Seis áreas:** Início, Limpeza (limpeza rápida, arquivos e programas), Memória (RAM, segundo plano e navegadores), Jogos (Modo Jogo, resolução e internet), Ajustes (desempenho, interface, serviços, privacidade e inicialização) e Configurações (geral, saúde do PC, drivers e antivírus).
- **Abre sozinho em segundo plano** ao ligar o PC (bandeja do sistema), com opção de desligar.
- Tema escuro.

## Requisitos

- Windows 10 ou 11
- .NET Framework 4.7.2 ou superior (já vem no Windows 10/11)
- Executar como administrador

## Como usar

1. Baixe o `DEOptimizer-vX.X.exe` na aba [Releases](../../releases).
2. Execute como administrador.
3. Escolha um nível em **Início** e aplique. Tudo pode ser revertido.

> **Recomendado:** crie um ponto de restauração do Windows antes de aplicar os ajustes.

## Aviso do antivírus

Por mexer em registro, serviços e tarefas agendadas, o Windows Defender e outros antivírus podem dar **falso positivo**. O código é aberto, então você pode revisar o que o app faz. O DE Optimizer **não se adiciona às exclusões do antivírus sozinho**: a tela **Configurações › Antivírus** apenas copia o caminho da pasta e abre a Segurança do Windows para você decidir.

## Como compilar

O projeto tem apenas código C#, sem dependências externas. O `build.sh` compila com o Roslyn do .NET SDK 8 e as referências do Mono (testado em Linux):

```bash
sudo apt install mono-devel dotnet-sdk-8.0
./build.sh
```

O executável sai em `out/`. Os caminhos do `build.sh` são de Debian/Ubuntu. Em outros sistemas, ajuste-os. O código usa recursos de C# moderno, então precisa do compilador Roslyn (o `csc.exe` antigo do .NET Framework não serve).

## Estrutura

```
src/
  Program.cs        ponto de entrada
  Core/             otimizações, presets, verificação, limpeza, modo jogo
  UI/               janelas, páginas, overlay e widgets
```

## Aviso

Use por sua conta e risco. O software é fornecido "como está", sem garantias. Os ajustes alteram configurações do sistema.

## Créditos

- [PresentMon](https://github.com/GameTechDev/PresentMon) (Intel, licença MIT), usado para medir FPS. Não vem incluído: baixe o `PresentMon.exe` e coloque na mesma pasta do app.
- Inspirações: Optimizer, Microsoft PC Manager, Firemin, Quick CPU e Process Lasso.

## Licença

[MIT](LICENSE) © 2026 Dias Experience
