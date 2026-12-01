# Modelo de classes observado

O diagrama diferencia os registros persistidos (`Operations`) do objeto de domínio transitório (`Employee`). As relações de persistência são atualmente armazenadas por identificadores e consultadas pelo `DataStore`; não são associações de navegação EF entre essas classes.

```mermaid
classDiagram
    class Staff {
        +Guid Id
        +string Name
        +string Registration
        +string Cpf
        +string Email
        +Guid DepartmentId
        +Guid? LeaderId
        +bool Active
    }
    class Team {
        +Guid Id
        +string Name
        +Guid? LeaderId
    }
    class Punch {
        +Guid Id
        +Guid EmployeeId
        +string Kind
        +DateTimeOffset At
        +string Source
        +PunchGeolocation Geolocation
    }
    class PunchGeolocation {
        +string Status
        +double Latitude
        +double Longitude
        +double AccuracyMeters
        +DateTimeOffset CapturedAt
        +string ReviewStatus
    }
    class Leave {
        +Guid Id
        +Guid EmployeeId
        +DateOnly Start
        +DateOnly End
        +string Status
    }
    class Account {
        +Guid Id
        +string Email
        +string Role
        +bool Active
        +Guid? EmployeeId
    }
    class Employee {
        +Guid Id
        +string Email
        +string RegistrationNumber
        +string FullName
        +string CPF
        +UpdateContact(email, phone)
        +ChangeDepartment(department)
        +ChangePosition(position)
        +AssignLeader(leader)
        +Activate()
        +Deactivate()
    }
    class Department {
        +Guid Id
        +string Name
        +UpdateDetails(name, description)
        +CountEmployees()
    }
    class Position {
        +Guid Id
        +string Name
        +UpdateDetails(name, description)
    }
    class Vacation {
        +VacationStatus Status
        +Request(employee, start, end, existing)
        +StartReview()
        +Approve(existing)
        +Reject()
        +Complete()
    }
    class TimeRecord {
        +TimeRecordType Type
        +DateTime DateTime
        +Register(employee, date, type, history)
        +Correct(date, user, reason, history)
    }
    class VacationStatus {
        <<enumeration>>
        Requested
        UnderReview
        Approved
        Rejected
        Completed
    }
    class IVacationDecision {
        <<interface>>
        +VacationStatus Result
        +Apply(vacation, existing)
    }
    class ApproveVacationDecision {
        +Apply(vacation, existing)
    }
    class RejectVacationDecision {
        +Apply(vacation, existing)
    }
    Staff "1" --> "0..*" Punch : EmployeeId
    Staff "1" --> "0..*" Leave : EmployeeId
    Team "1" --> "0..*" Staff : DepartmentId
    Staff "0..1" --> "0..*" Staff : LeaderId
    Staff "0..1" --> "0..*" Account : EmployeeId
    Punch "1" *-- "0..1" PunchGeolocation : snapshot no ciclo de vida do ponto
    Employee --> Department : referência transitória
    Employee --> Position : referência transitória
    Employee "0..1" --> "0..1" Employee : líder transitório
    Employee "1" --> "0..*" TimeRecord : histórico validado
    Vacation --> VacationStatus
    ApproveVacationDecision ..|> IVacationDecision
    RejectVacationDecision ..|> IVacationDecision
    WorkspaceController ..> Vacation : valida fluxo persistido
    WorkspaceController ..> IVacationDecision : dispatch por status
```

`Staff`, `Team`, `Punch`, `Leave` e `Account` são os tipos de `Operations/Models.cs` mapeados no `TimeIdDbContext`. `Employee`, `Department`, `Position`, `TimeRecord` e `Vacation` são objetos de domínio. `EmployeeService` usa `Employee` ao salvar funcionários; `WorkspaceController` reconstrói `TimeRecord` para validar a sequência e usa `Vacation` para validar períodos e transições antes de gravar em `Leave`.

## Limites e discrepâncias

- Multiplicidades do diagrama descrevem as relações pretendidas pelos identificadores e consultas; o banco não declara chaves estrangeiras para essas ligações.
- Um funcionário pode estar vinculado a zero ou mais contas segundo o formato e o mapeamento atuais; a aplicação trabalha normalmente com uma conta vinculada, mas não há restrição única no banco para impor esse máximo.
- `PunchGeolocation` é parte composta de `Punch`: o snapshot é persistido na mesma coluna JSON e só existe no ciclo de vida da marcação.
- `Leave` continua sendo o formato persistido com status textual por compatibilidade da API. A aplicação traduz o registro para `Vacation`, executa transições guardadas e persiste o status resultante.
- `Employee` tem alguns métodos de comportamento, mas propriedades centrais ainda têm setters públicos e as regras de unicidade e ciclos consultam o conjunto no serviço.
- O contrato `IVacationDecision` tem duas implementações em uso: aprovação confere sobreposição e recusa encerra a análise sem reservar período. `WorkspaceController` seleciona a estratégia conforme o status recebido.
- Invariantes atribuídas: `TimeRecord` protege sequência, limite diário e intervalo mínimo; `Vacation` protege período, sobreposição e transições de estado.
