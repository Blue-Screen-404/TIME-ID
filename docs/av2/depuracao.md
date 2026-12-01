# Registro de depuração

## Defeito reproduzível

O harness `tests/Geolocation` não compilava contra as assinaturas atuais do backend. A falha era reproduzível com:

```powershell
dotnet build tests/Geolocation/Geolocation.Tests.csproj
```

## Esperado e observado antes da correção

- **Esperado:** o harness compila e inicializa o `DataStore` e `WorkspaceController` usando as dependências atuais.
- **Observado:** quatro erros `CS7036`: três chamadas a `DataStore` não forneciam `IDbContextFactory<TimeIdDbContext>` e `IWebHostEnvironment`; uma chamada a `WorkspaceController` não fornecia `EmployeeService` e `DepartmentService`.
- **Reprodução adicional:** depois de corrigir as assinaturas, a exclusão do banco de teste falhava porque o pool SQLite mantinha o arquivo aberto.

## Hipótese e investigação

Hipótese: o harness ainda usava construtores de uma versão anterior, anterior à migração do armazenamento para EF Core/SQLite e à injeção de serviços no controller. A saída do compilador apontou os locais e os parâmetros ausentes. A inspeção das assinaturas em `Operations/DataStore.cs`, `Controllers/WorkspaceController.cs` e do registro de `AddDbContextFactory` em `Program.cs` confirmou a hipótese. Para a falha de limpeza, a inspeção do ciclo de vida da conexão identificou o pooling SQLite como causa.

## Correção aplicada e resultado

O harness agora cria uma `IDbContextFactory<TimeIdDbContext>` apontada a um SQLite temporário, injeta essa factory e os serviços necessários, desativa pooling para esse arquivo e limpa também os pools antes de removê-lo.

Após a correção:

```powershell
dotnet build tests/Geolocation/Geolocation.Tests.csproj
dotnet run --project tests/Geolocation/Geolocation.Tests.csproj
```

O build terminou com zero erros e zero avisos; a execução passou pelos cenários de domínio, falhas e geolocalização.

## Técnica e comparação

Foi usada análise de diagnóstico do compilador e comparação das assinaturas, em vez de breakpoint. Para erros de compilação, o diagnóstico estático identifica diretamente o argumento ausente antes de existir execução para depurar. Um breakpoint seria a alternativa adequada para falhas que dependem do estado durante a execução; neste caso, não reduziria o problema mais rápido.
