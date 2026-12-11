grammar Fortran;

options { caseInsensitive = true; }

compilationUnit : EOL* programUnit+ EOF ;

// mainProgram comes last: without that, "recursive subroutine s ... end" could be a program without
// a header whose first statement is unsupported
programUnit 
    : subroutineDef
    | functionDef
    | mainProgram 
    ;

//Program

mainProgram : (PROGRAM ID eos)? specPart execPart containsPart? endProgram ;

endProgram : (END_PROGRAM | END) ID? eos ; 

containsPart : CONTAINS eos (subroutineDef | functionDef)* ;

subroutineDef
    : procPrefix? SUBROUTINE ID ('(' paramList? ')')? eos
      specPart execPart containsPart?
      (END_SUBROUTINE | END) ID? eos
    ;

functionDef
    : (procPrefix typeSpec? | typeSpec procPrefix?)? FUNCTION ID '(' paramList? ')' resultClause? eos
      specPart execPart containsPart?
      (END_FUNCTION | END) ID? eos
    ;

// "recursive"; AstBuilder checks the word, so it does not have to be reserved
procPrefix : ID ;

paramList : ID (',' ID)* ;

resultClause : ID '(' ID ')' ;

//Declarations
specPart : implicitStmt? declaration* ;

implicitStmt : IMPLICIT_NONE eos ;

declaration : typeSpec (',' attr)* '::'? entityDecl (',' entityDecl)* eos ;

typeSpec 
     : INTEGER kindSelector?
     | REAL kindSelector?
     | DOUBLE_PRECISION
     | LOGICAL kindSelector?
     | CHARACTER kindSelector?
     ;

kindSelector : '(' typeParam (',' typeParam)* ')' ;

typeParam : (ID '=')? (expr | '*') ;

attr
    : PARAMETER
    | INTENT '(' ID ID? ')'
    | DIMENSION '(' dimSpec (',' dimSpec)* ')'
    | ID
    ;

entityDecl
    : ID ('(' dimSpec (',' dimSpec)* ')')? ('=' expr)?
    ;

dimSpec
    : expr ':' ( expr | '*' )
    | expr ':'
    | expr
    | ':'
    | '*'
    ;

//Statements
execPart : block ;

block : stmt* ;

stmt
    : actionStmt
    | ifConstruct
    | logicalIfStmt
    | doWhileConstruct
    | doConstruct
    | doInfiniteConstruct
    | unsupportedStmt
    ;

actionStmt
    : assignmentStmt
    | callStmt
    | printStmt
    | readStmt
    | writeStmt
    | exitStmt
    | cycleStmt
    | stopStmt
    | returnStmt
    | continueStmt
    ;

assignmentStmt : expr '=' expr eos ;

callStmt : CALL ID ('(' (expr (',' expr)*)? ')')? eos ;

printStmt : PRINT ioFormat (',' exprList)? eos ;

readStmt 
: READ ioFormat (',' exprList)? eos 
| READ '(' ioUnit ',' ioFormat ')' exprList? eos 
;

writeStmt : WRITE '(' ioUnit ',' ioFormat ')' exprList? eos ;

ioUnit : '*' | expr ;

ioFormat : '*' | STRING_LIT ;

exitStmt     : EXIT ID? eos ;
cycleStmt    : CYCLE ID? eos ;
stopStmt     : STOP expr? eos ;
returnStmt   : RETURN eos ;
continueStmt : CONTINUE eos ;

logicalIfStmt : IF '(' expr ')' actionStmt ;

ifConstruct
    : IF '(' expr ')' THEN eos block
      (ELSE_IF '(' expr ')' THEN eos block)*
      (ELSE eos block)?
      END_IF eos
    ;

doWhileConstruct : DO WHILE '(' expr ')' eos block END_DO eos ;

doConstruct : DO ID '=' expr ',' expr (',' expr)? eos block END_DO eos ;

doInfiniteConstruct : DO eos block END_DO eos ;

unsupportedStmt : (ID | INT_LIT | PARAMETER) ~EOL* eos ;

exprList : expr (',' expr)* ;

eos : EOL+ ;

//Expressions
exprOnly : expr EOL* EOF ;

expr 
     : '(' expr ')'                                     #Paren
     | <assoc=right> expr '**' expr                     #Power
     | expr mulOp expr                                  #MulDiv
     | addOp expr                                       #Unary
     | expr addOp expr                                  #AddSub
     | expr '//' expr                                   #Concat
     | expr relOp expr                                  #Relational
     | NOT expr                                         #Not
     | expr AND expr                                    #And
     | expr OR expr                                     #Or
     | expr eqvOp expr                                  #Eqv
     | callName '(' (subscript (',' subscript)*)? ')'   #NameOrCall
     | ID                                               #Variable
     | INT_LIT                                          #IntLit
     | REAL_LIT                                         #RealLit
     | STRING_LIT                                       #StringLit
     | LOGICAL_LIT                                      #LogicalLit
     | '[' exprList ']'                                 #ArrayConstructor
     | '(/' exprList '/)'                               #ArrayConstructor2
     ;

callName
    : ID
    | REAL
    ;

subscript
    : expr
    | expr? ':' expr? (':' expr)?
    ;

//Operators
mulOp : '*' | '/' ;
addOp : '+' | '-' ;
relOp : EQ | NE | LT | LE | GT | GE ;
eqvOp: EQV | NEQV ;

//Key words
PROGRAM : 'program';
END_PROGRAM      : 'end' [ \t]* 'program' ;
SUBROUTINE       : 'subroutine' ;
END_SUBROUTINE   : 'end' [ \t]* 'subroutine' ;
FUNCTION         : 'function' ;
END_FUNCTION     : 'end' [ \t]* 'function' ;
CONTAINS         : 'contains' ;
IMPLICIT_NONE    : 'implicit' [ \t]+ 'none' ;

INTEGER   : 'integer' ;
REAL      : 'real' ;
LOGICAL   : 'logical' ;
CHARACTER : 'character' ;
DOUBLE_PRECISION : 'double' [ \t]+ 'precision' ;
PARAMETER        : 'parameter' ;
DIMENSION        : 'dimension' ;
INTENT           : 'intent' ;

IF               : 'if' ;
THEN             : 'then' ;
ELSE_IF          : 'else' [ \t]* 'if' ;
ELSE             : 'else' ;
END_IF           : 'end' [ \t]* 'if' ;
DO               : 'do' ;
WHILE            : 'while' ;
END_DO           : 'end' [ \t]* 'do' ;
CALL             : 'call' ;
PRINT            : 'print' ;
READ             : 'read' ;
WRITE            : 'write' ;
EXIT             : 'exit' ;
CYCLE            : 'cycle' ;
STOP             : 'stop' ;
RETURN           : 'return' ;
CONTINUE         : 'continue' ;
END              : 'end' ;

//Literals
INT_LIT   : [0-9]+ KIND? ;

REAL_LIT       
     : [0-9]+ '.' [0-9]* EXPONENT? KIND?
     | '.' [0-9]+ EXPONENT? KIND?
     | [0-9]+ EXPONENT KIND?
     ;

STRING_LIT     
     : '\'' ( ~['\r\n&] | '\'\'' | STR_CONT | '&' )* '\''
     | '"' ( ~["\r\n&]  | '""'   | STR_CONT | '&')* '"'
     ;

LOGICAL_LIT : '.true.' | '.false.' ;

fragment KIND  : '_' [a-z0-9]+ ;
fragment EXPONENT : [ed] [+\-]? [0-9]+ ;
fragment LINE_ENDING : [ \t]* ('!' ~[\r\n]*)? '\r'? '\n' ;
fragment STR_CONT : '&' LINE_ENDING [ \t]* '&'? ;

//Logical operators
AND  : '.and.' ;
OR   : '.or.' ;
NOT  : '.not.' ;
EQV  : '.eqv.' ;
NEQV : '.neqv.' ;

//Relational operators
EQ   : '==' | '.eq.' ;
NE   : '/=' | '.ne.' ;
LT   : '<'  | '.lt.' ;
LE   : '<=' | '.le.' ;
GT   : '>'  | '.gt.' ;
GE   : '>=' | '.ge.' ;

//Identifiers
ID   : [a-z] [a-z0-9_]* ;

//Comments, whitespace characters, etc.
CONT   : '&' LINE_ENDING [ \t]* '&'? -> skip ;
COMMENT: '!' ~[\r\n]* -> skip ; 
WS     : [ \t]+ -> skip ;
EOL    : ('\r'? '\n' | ';' )+ ;