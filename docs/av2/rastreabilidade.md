# Matriz de rastreabilidade AV2

| Fluxo | Regra | Implementação | Verificação automatizada |
|---|---|---|---|
| F1 — Manter funcionário | RN01 — CPF válido e sem duplicidades | `Services/EmployeeService.cs`: `ValidCpf`, `Save` | `scripts/Test-Crud.ps1`: cadastro válido, CPF inválido, duplicidade |
| F1 — Manter funcionário | RN02 — liderança ativa, sem autorreferência ou ciclo | `Services/EmployeeService.cs`: `WouldCreateLeadershipCycle`, `Save`; `Dominios/Employee/Colaborador.cs`: `AssignLeader` | `scripts/Test-Crud.ps1`: atribui líder ativo, rejeita ciclo e confere estado após recusa |
| F1 — Manter funcionário | RN05 — preservar histórico | `Services/EmployeeService.cs`: `Delete` | `scripts/Test-Crud.ps1`: recusa exclusão com histórico e permite exclusão sem histórico |
| F2 — Solicitar/analisar férias | RN03 — admissão, duração e sobreposição | `Dominios/Ferias-feriados/Vacation.cs`; `VacationDecision.cs`; `Controllers/WorkspaceController.cs`: `SaveLeave` | `tests/Geolocation`: período válido/inválido, transição e sobreposição; `scripts/Test-Crud.ps1`: limites, sobreposição, aprovação e autorização |
| F3 — Registrar ponto | RN04 — férias aprovadas, sequência, quatro marcações e 30 segundos | `Dominios/Controle-de-ponto/Dominio-contr/TimeRecord.cs`; `Controllers/WorkspaceController.cs`: `RegisterPunch` | `tests/Geolocation`: sequência, intervalo mínimo e quinta marcação; `scripts/Test-Crud.ps1`: ponto válido, clique duplicado e bloqueio em férias |

## Integração e persistência

`scripts/Test-Crud.ps1` chama a API HTTP, verifica respostas de regra e relê o estado após reiniciar o servidor. O harness `tests/Geolocation` verifica a escrita transacional do controller e recarrega o SQLite temporário para confirmar persistência. Os arquivos de teste usam dados temporários; não apontam ao banco normal do projeto.
