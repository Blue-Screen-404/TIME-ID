# Especificação de alteração para DsCode

## Pedido

No TIME-ID, integre as invariantes de férias e registro de ponto ao fluxo ativo do backend. Preserve os contratos HTTP e o formato persistido atual. Use objetos de domínio para validar períodos, transições de estado, sequência, limite de quatro marcações diárias e intervalo mínimo de 30 segundos. Para decisões de férias, use um contrato comum com comportamentos distintos de aprovação e recusa. Centralize respostas de falhas inesperadas sem expor mensagens internas.

## Limites

- Mantenha `Leave` como formato persistido e compatível com clientes atuais; execute suas regras por `Vacation` antes de persistir.
- Mantenha os quatro nomes de marcação atuais e o horário oficial definido pelo servidor.
- Não persista alterações parciais se uma validação falhar.
- Não registre segredos, CPFs de dados reais ou conteúdo de bancos locais nos testes.

## Critérios de aceitação

1. Férias aprovadas passam pelas transições permitidas; decisão ou período de férias já analisadas não podem ser alterados para um estado inválido.
2. Períodos invertidos, anteriores à admissão, acima de 14 dias ou sobrepostos são recusados sem mutação.
3. O registro de ponto aplica sequência, limite de quatro por dia e intervalo de 30 segundos no objeto de domínio usado pelo controller.
4. Uma recusa deixa o objeto e os dados persistidos em estado válido.
5. Erros conhecidos retornam status e mensagem apropriados; exceções inesperadas retornam 500 genérico e são registradas no log.
6. O build do backend e o harness automatizado passam; os scripts HTTP conferem API e persistência.

## Evidências da inspeção do resultado

Esta especificação foi aplicada nesta alteração do repositório e o resultado foi inspecionado com o diff local e build/testes. Os pontos de entrada são `WorkspaceController.SaveLeave`, `WorkspaceController.RegisterPunch`, `Vacation`, `TimeRecord`, `VacationDecision.cs` e `ApiExceptionMiddleware.cs`. O comando `dotnet run --project tests/Geolocation/Geolocation.Tests.csproj` passou nos cenários de domínio, tratamento de falhas e geolocalização. Os scripts HTTP foram preparados para a verificação de integração com servidor.

**Registro honesto:** a especificação está pronta para uso no DsCode, mas esta execução foi feita no Codex; não há evidência de que o DsCode tenha sido aberto ou executado nesta sessão.
