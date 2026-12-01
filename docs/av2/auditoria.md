# Rastreabilidade e auditoria AV2

Estados usados: **atendido** = há implementação ou evidência suficiente no repositório; **pendente** = depende de execução/ferramenta externa que não foi comprovada nesta sessão. O estado não representa nota garantida; a avaliação final cabe ao docente.

## Resumo da inspeção e execução

- **Integrantes:** os nomes do README foram confirmados pelo grupo como completos.
- **Modelo e orientação a objetos:** o diagrama e as decisões descrevem entidades do código atual. `Vacation` e `TimeRecord` são usados nos fluxos do controller; `IVacationDecision` possui estratégias distintas para aprovação e recusa.
- **Regras e persistência:** a integração rejeita transições inválidas antes de persistir. Testes confirmam que recusas não deixam alterações parciais.
- **Exceções:** middleware retorna 400/404 para falhas conhecidas e 500 genérico para inesperadas; os cenários foram exercitados.
- **Histórico, depuração e requisitos:** revisão do diff, registro do erro real do harness, matriz de rastreabilidade e especificação de alteração foram adicionados em `docs/av2/`.

## Verificações executadas

| Verificação | Resultado |
|---|---|
| Build do backend no checkout atual | Passou, 0 avisos e 0 erros |
| Harness `tests/Geolocation` | 71 verificações passaram |
| `scripts/Test-Crud.ps1` | Todas as verificações passaram (76) |
| `scripts/Test-Geolocation.ps1` | 121 verificações passaram |
| Cópia limpa: build + harness | Passaram; a consulta de auditoria de vulnerabilidade do NuGet gerou aviso por falta de acesso à internet |
| Cópia limpa: scripts HTTP | Não comprovados: o processo iniciou, mas o ambiente não permitiu a chamada HTTP local nessa execução. Os mesmos scripts passaram no checkout atual. |
| `git diff --check` | Passou, sem erros de whitespace |

## Pendências reais

- **E01–E06 e G02:** evidência de uso/executação no DsCode. A alteração deste projeto foi feita no Codex; não é correto declarar uso do DsCode sem ter sido executado.
- **Execução HTTP em cópia limpa:** não foi confirmada por limitação de comunicação local no ambiente da cópia. As suítes HTTP foram executadas e passaram no checkout atual.

Os demais critérios da matriz foram atualizados com base no código, documentos e execuções acima. Isso não garante uma nota específica.

## Índice

Consulte [`evidencias.json`](evidencias.json) para os 40 critérios, estados binários e caminhos de evidência.
