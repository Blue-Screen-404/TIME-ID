# Revisão de alteração funcional

## Alteração selecionada

- Commit: `3787f6c3c9d6e3928989b98dd445cdd6ab512514` (`feat: implementa geolocalização no registro de ponto`).
- Base comparada: `f193d8bc3ebd2202f7198bafd08d2a6dbc668a87`.
- Requisito relacionado: RF-GEO01 — ao registrar ponto, o backend deve validar a posição conforme os locais de trabalho aplicáveis e guardar um snapshot de captura para análise posterior.
- Diff verificável: `git diff f193d8bc3ebd2202f7198bafd08d2a6dbc668a87 3787f6c3c9d6e3928989b98dd445cdd6ab512514 -- TIME-ID_OFC/Time-ID_backend/Controllers/WorkspaceController.cs TIME-ID_OFC/Time-ID_backend/Operations/PunchGeolocation.cs TIME-ID_OFC/Time-ID_backend/Services/GeolocationValidationService.cs TIME-ID_OFC/Time-ID_backend/Services/PunchGeolocationService.cs`.

## Arquivos e escopo

O controller de ponto passou a chamar `PunchGeolocationService.Capture` antes de persistir a marcação. O serviço compõe a validação de coordenadas, precisão, idade da captura e justificativa; `GeolocationValidationService` classifica a distância em relação aos locais aplicáveis. `PunchGeolocation` guarda o snapshot e os dados para revisão. O endpoint de revisão foi incluído para registrar decisão, responsável, motivo e horário.

O diff também altera DTOs, configurações, persistência, serviços de local de trabalho, frontend e documentação. Esses arquivos fazem parte do fluxo de geolocalização. Não foi identificada mudança fora desse escopo na seleção revisada.

## Impacto e verificação

- Contrato HTTP: `POST /api/workspace/punches` aceita dados opcionais de localização e pode recusar capturas inválidas ou sem justificativa quando houver regra aplicável.
- Persistência: o snapshot fica associado à marcação em `Punch.Geolocation`; o modelo EF serializa o objeto no registro da marcação.
- Falhas: a validação acontece antes de adicionar `Punch` ao estado transacional; se falhar, `DataStore.Write` não publica a cópia de trabalho.
- Verificações executadas nesta revisão: `dotnet build TIME-ID_OFC/Time-ID_backend/TIME-ID_OFC.csproj` e `dotnet run --project tests/Geolocation/Geolocation.Tests.csproj`. Os cenários incluem coordenadas, precisão, captura antiga/futura, justificativa, persistência, recusa de revisão e retenção.

## Avaliação de design

- **Coesão:** a captura e a validação foram separadas do controller em serviços específicos. O controller ainda coordena autorização, jornada e gravação, mas não calcula distâncias.
- **Acoplamento:** `PunchGeolocationService` depende de `Database`, `Staff` e dos serviços de geolocalização concretos. Essa dependência mantém a avaliação na mesma cópia transacional, porém deixa a integração ligada ao modelo atual de armazenamento.
- **Encapsulamento e ciclo de vida:** os dados da captura formam um snapshot ligado à marcação. A marcação persiste e remove o snapshot junto com `Punch`, sem recalcular a avaliação quando o local de trabalho muda.

## Parecer

**Aceitar a alteração.** Ela implementa RF-GEO01 e preserva a atomicidade da gravação. A inspeção e os cenários existentes sustentam a conclusão. A decisão não implica que todos os demais itens da AV2 estejam concluídos.
