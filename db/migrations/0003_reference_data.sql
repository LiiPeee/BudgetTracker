-- Registros de apoio que o código espera (iguais aos enums). Os de produção já são estes,
-- conferidos em 27/11/2026: lá este script não altera nada. Pode ser rodado mais de uma vez.
BEGIN;

INSERT INTO typetransaction (id, name) VALUES (1, 'EXPENSE'), (2, 'INCOME')
ON CONFLICT (id) DO NOTHING;

INSERT INTO typecontact (id, name) VALUES (1, 'PERSONAL'), (2, 'BUSINESS')
ON CONFLICT (id) DO NOTHING;

INSERT INTO recurrence (id, name) VALUES
    (1, 'NONE'), (2, 'DAILY'), (3, 'BIWEEKLY'), (4, 'MONTHLY'), (5, 'OCCASIONALLY')
ON CONFLICT (id) DO NOTHING;

INSERT INTO category (id, name) VALUES
    (1, 'MORADIA'), (2, 'TRANSPORTE'), (3, 'ALIMENTACAO'), (4, 'SAUDE'), (5, 'EDUCACAO'),
    (6, 'LAZER'), (7, 'BENS_PESSOAIS'), (8, 'INVESTIMENTO'), (9, 'RENDA_VARIAVEL'),
    (10, 'BENEFICIOS'), (11, 'SALARIO'), (12, 'CONFORTO'), (13, 'OUTROS')
ON CONFLICT (id) DO NOTHING;

-- Os ids acima foram informados à mão; a sequência precisa continuar depois do maior.
SELECT setval(pg_get_serial_sequence('category', 'id'), (SELECT max(id) FROM category));

COMMIT;
