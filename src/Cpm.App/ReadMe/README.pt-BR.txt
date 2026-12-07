Profile Manager for Claude
==========================

Gerencie todas as suas contas do Claude em um só computador. Abra a conta certa, proteja as sessões
locais, transfira-as para um novo PC e libere o espaço que o Claude ocupa sem necessidade. Cada alteração
precisa da sua confirmação.

Aplicativo não oficial, desenvolvido de forma independente da Anthropic.


O que você pode fazer
---------------------
- Perfis: cada perfil tem sua própria instância do Claude Desktop, com conta, conversas, sessões e
  configurações separadas. Você pode adicionar e excluir perfis, mudar o nome ou a cor de cada um. Cada
  perfil recebe um atalho na Área de Trabalho e no menu Iniciar (“Claude <nome>”).
- Sessões: veja as sessões locais do Claude Code de todos os perfis, tanto da aba Code quanto do
  terminal. Confira quais o Claude excluirá em breve ao fim do prazo de retenção. Você pode abri-las,
  exportá-las ou fazer backup.
- Backup e transferência: salve perfis ou sessões individuais em um arquivo .cpm, que pode ser protegido
  por senha. Restaure um backup como um novo perfil, dentro de um perfil existente ou no lugar dele. A
  transferência para outro PC empacota os perfis e os extrai no novo computador, mesmo que o nome de
  usuário ou as letras das unidades sejam diferentes.
- Limpeza: confira o espaço ocupado por caches, logs, versões antigas e sessões antigas do Claude. Marque
  os itens que deseja limpar para liberar espaço.
- Diagnóstico: verifique a instalação do Claude, os atalhos, as sessões salvas na pasta errada e as que o
  Claude excluirá em breve. O botão Corrigir aparece quando há uma correção disponível. A cópia do
  relatório omite a pasta pessoal, os endereços de e-mail e o nome de usuário.


Como o aplicativo protege seus dados
------------------------------------
- Nunca lê seus tokens de acesso nem suas senhas. Os dados de login só são incluídos na cópia completa
  para este PC, que exige senha.
- Nunca exclui nem move as pastas do perfil principal.
- Perfis e sessões excluídos ficam em quarentena por 7 dias para que você possa recuperá-los. O mesmo
  vale para os seguintes itens da limpeza: sobras de perfis excluídos, inicializadores antigos, pastas
  antigas de backup e sessões antigas. Caches, logs, arquivos temporários, versões antigas do Claude
  Code, histórico antigo de ações que podem ser desfeitas e backups automáticos antigos são excluídos
  imediatamente. Cada linha da tela de limpeza informa o que acontecerá. Para esvaziar a quarentena
  definitivamente antes do prazo, selecione os itens excluídos mantidos para recuperação e digite quantos
  são.
- Enquanto o Claude estiver aberto para um perfil, os dados desse perfil não serão alterados. Nesse
  período, só é possível limpar arquivos de log antigos. Feche o Claude primeiro com o botão Fechar.
- Suas conversas ficam na sua conta do Claude on-line. Para guardar uma cópia neste PC, use a exportação
  oficial do Claude.


Requisitos
----------
- Windows 10 ou 11 com o Claude Desktop instalado pela Microsoft Store ou pelo instalador independente.
  Abra o Claude uma vez antes de adicionar perfis.
- Cerca de 200 MB de espaço livre para o aplicativo, além de espaço para os backups.


Primeiros passos
----------------
1. Feche o Claude.
2. Abra o Profile Manager for Claude. Na primeira execução, ele localiza seus perfis, oferece a opção de
   importar os criados com scripts antigos e sugere uma pasta para os backups.
3. Adicione um perfil, abra-o pelo atalho e entre com a conta que deseja usar nele.
4. Faça seu primeiro backup na aba de backup e transferência.

Você pode executar o aplicativo diretamente da pasta ou instalá-lo para seu usuário em Sobre > Instalar
neste PC. Depois da instalação, os atalhos continuam funcionando mesmo se você mover ou excluir o arquivo
baixado.


Onde ficam os arquivos
----------------------
- Configurações, lista de perfis, histórico de atividades e quarentena:
  %LOCALAPPDATA%\ClaudeProfileManager
- Backups: a pasta que você escolher. Por padrão, é “Claude Backups” em uma unidade com espaço livre.
- Os arquivos de cada perfil permanecem onde o Claude os mantém.


Transferência para um novo PC
-----------------------------
1. No novo PC, instale o Claude, abra-o uma vez e feche-o.
2. Instale este aplicativo.
3. Copie o arquivo de backup (.cpm) para o novo PC.
4. Abra o arquivo neste aplicativo. Na aba de backup e transferência, escolha a transferência para outro
   PC e a opção de extrair.
5. Entre em cada perfil com a conta usada anteriormente.
6. Leve as pastas dos projetos ou indique onde elas estão ao extrair o backup.
A transferência de sessões do Cowork ainda não foi testada.


Licença
-------
Profile Manager for Claude, de Philip Droubi - https://github.com/Philip-Droubi
Copyright (C) 2026 Philip Droubi. Software livre e de código aberto sob a Licença Pública Geral GNU,
exclusivamente na versão 3, com termos adicionais (seção 7). Consulte LICENSE.txt e NOTICE.txt. “Claude”
é uma marca comercial da Anthropic. A Anthropic não desenvolve, endossa nem oferece suporte a este
aplicativo.

O guia do usuário está na seção de dicas e perguntas frequentes. Na seção Sobre, você pode recuperar
backups e sessões excluídos durante 7 dias.
