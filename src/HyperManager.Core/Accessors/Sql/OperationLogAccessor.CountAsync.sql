SELECT
    COUNT(*)
FROM
    OperationLog
WHERE
    1 = 1
/*% if (IsNotNull(keyword)) { */
    AND (HostName LIKE /*@ keyword */'' ESCAPE '\' OR VmName LIKE /*@ keyword */'' ESCAPE '\')
/*% } */
